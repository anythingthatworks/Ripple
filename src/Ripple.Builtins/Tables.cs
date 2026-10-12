using System.Collections;
using System.Collections.Immutable;

namespace Ripple.Builtins;

/// <summary>Answers questions about entity lifetime. Implemented by the runtime's entity store.</summary>
public interface IEntityStatus
{
    /// <summary>The entity exists and is visible to queries.</summary>
    bool IsLive(int id);

    /// <summary>The entity was spawned this frame; it becomes live at the end of the frame.</summary>
    bool IsPendingSpawn(int id);
}

/// <summary>
/// Untyped storage behind a <see cref="Component{T}"/>. Lives in the host, outside the compiled
/// program, so values survive hot reloads. Values of newly spawned entities are kept in a pending
/// area until the end of the frame. Live values are an immutable map, so a snapshot of the table (history, Previous,
/// enumeration while writing) is a reference copy that costs nothing.
/// </summary>
public sealed class ComponentTable
{
    private ImmutableSortedDictionary<int, object?> _live = ImmutableSortedDictionary<int, object?>.Empty;
    private readonly Dictionary<int, object?> _pending = new();
    private readonly IEntityStatus _entities;

    public string Name { get; }
    public Type ValueType { get; private set; }
    public bool ReadOnly { get; }

    /// <summary>Incremented on every write that changes the table. Used for change detection.</summary>
    public long Version { get; private set; }

    /// <summary>Called on every component read and write when set (sandbox replays only; null in live runs).</summary>
    public IComponentObserver? Observer { get; set; }

    public ComponentTable(string name, Type valueType, IEntityStatus entities, bool readOnly = false)
    {
        Name = name;
        ValueType = valueType;
        _entities = entities;
        ReadOnly = readOnly;
    }

    public int LiveCount => _live.Count;

    public IEnumerable<int> LiveIds => _live.Keys;

    /// <summary>The live values (entity id → value), in id order. Immutable: later writes do not change it.</summary>
    public ImmutableSortedDictionary<int, object?> Live => _live;

    /// <summary>Pending values of entities spawned this frame (empty at frame boundaries).</summary>
    public int PendingCount => _pending.Count;

    public bool Has(Entity e) => _live.ContainsKey(e.Id) || _pending.ContainsKey(e.Id);

    public bool HasLive(int id) => _live.ContainsKey(id);

    public bool TryGet(Entity e, out object? value)
    {
        var found = _live.TryGetValue(e.Id, out value) || _pending.TryGetValue(e.Id, out value);
        if (found) Observer?.Read(this, e.Id, value);
        return found;
    }

    public object? Get(Entity e)
    {
        if (TryGet(e, out var value)) return value;
        throw new KeyNotFoundException($"Entity {e} has no '{Name}' component.");
    }

    public void Set(Entity e, object? value)
    {
        if (ReadOnly) throw new InvalidOperationException($"Previous({Name}) is read-only.");
        if (_entities.IsPendingSpawn(e.Id))
        {
            var had = _pending.TryGetValue(e.Id, out var old);
            if (had && Equals(old, value)) return;
            _pending[e.Id] = value;
            Version++;
            Observer?.Wrote(this, e.Id, had ? old : null, value);
        }
        else if (_entities.IsLive(e.Id))
        {
            var had = _live.TryGetValue(e.Id, out var old);
            if (had && Equals(old, value)) return;
            _live = _live.SetItem(e.Id, value);
            Version++;
            Observer?.Wrote(this, e.Id, had ? old : null, value);
        }
        else throw new InvalidOperationException($"Cannot set '{Name}' on entity {e}: it does not exist.");
    }

    public bool Remove(Entity e)
    {
        if (ReadOnly) throw new InvalidOperationException($"Previous({Name}) is read-only.");
        var removed = RemoveLive(e.Id) | _pending.Remove(e.Id);
        if (removed) Version++;
        return removed;
    }

    private bool RemoveLive(int id)
    {
        if (!_live.ContainsKey(id)) return false;
        _live = _live.Remove(id);
        return true;
    }

    /// <summary>Live entries in entity-id order, copied into an array.</summary>
    public KeyValuePair<int, object?>[] SnapshotLive() => _live.ToArray();

    // ---- Host-side operations (not reachable from Ripple programs) ----

    /// <summary>Moves a spawned entity's pending values into the live set.</summary>
    public bool Promote(int id)
    {
        if (!_pending.Remove(id, out var value)) return false;
        _live = _live.SetItem(id, value);
        Version++;
        return true;
    }

    /// <summary>Removes an entity entirely (end-of-frame destroy).</summary>
    public bool Purge(int id)
    {
        var removed = RemoveLive(id) | _pending.Remove(id);
        if (removed) Version++;
        return removed;
    }

    /// <summary>Replaces live contents (used for state migration).</summary>
    public void ReplaceLive(IEnumerable<KeyValuePair<int, object?>> entries, Type? newValueType = null) =>
        ReplaceLive(ImmutableSortedDictionary.CreateRange(entries), newValueType);

    /// <summary>Replaces live contents with an existing map (Previous snapshots): no copy.</summary>
    public void ReplaceLive(ImmutableSortedDictionary<int, object?> live, Type? newValueType = null)
    {
        _live = live;
        if (newValueType is not null) ValueType = newValueType;
        Version++;
    }

    /// <summary>Puts back the live values and version a history snapshot recorded; nothing is pending at a frame boundary.</summary>
    public void Restore(ImmutableSortedDictionary<int, object?> live, long version)
    {
        _live = live;
        _pending.Clear();
        Version = version;
    }

    public void ReplacePending(IEnumerable<KeyValuePair<int, object?>> entries)
    {
        _pending.Clear();
        foreach (var (k, v) in entries) _pending[k] = v;
    }

    public KeyValuePair<int, object?>[] SnapshotPending() => _pending.ToArray();

    /// <summary>Host-side write that bypasses spawn buffering (debug/test API).</summary>
    public void SetLiveDirect(int id, object? value)
    {
        _live = _live.SetItem(id, value);
        Version++;
    }
}

/// <summary>Sees component reads and writes in a sandbox replay (H5 deep mode).</summary>
public interface IComponentObserver
{
    void Read(ComponentTable table, int entity, object? value);

    /// <summary>A write that changed the value; <paramref name="before"/> is null for an entity that had no value.</summary>
    void Wrote(ComponentTable table, int entity, object? before, object? after);

    /// <summary>The whole table was enumerated (a <c>foreach</c> over it).</summary>
    void Enumerated(ComponentTable table);
}

/// <summary>Untyped storage behind an <see cref="Event{T}"/>.</summary>
public sealed class EventQueue
{
    private readonly List<object?> _items = new();

    public string Name { get; }
    public Type ValueType { get; }
    public bool ReadOnly { get; }

    public EventQueue(string name, Type valueType, bool readOnly = false)
    {
        Name = name;
        ValueType = valueType;
        ReadOnly = readOnly;
    }

    public int Count => _items.Count;

    public IReadOnlyList<object?> Items => _items;

    public void Add(object? item)
    {
        if (ReadOnly) throw new InvalidOperationException($"Previous({Name}) is read-only.");
        _items.Add(item);
    }

    public void Clear() => _items.Clear();

    public void ReplaceAll(IEnumerable<object?> items)
    {
        _items.Clear();
        _items.AddRange(items);
    }
}

/// <summary>
/// A component table: maps <see cref="Entity"/> to a value of type <typeparamref name="T"/>.
/// Indexer reads, <see cref="Has"/>, <see cref="TryGet"/>, <see cref="Count"/> and enumeration are reads;
/// indexer writes and <see cref="Remove"/> are writes.
/// </summary>
public sealed class Component<T> : IEnumerable<(Entity Entity, T Value)>
{
    public ComponentTable Table { get; }

    public Component(ComponentTable table) => Table = table;

    public T this[Entity e]
    {
        get => (T)Table.Get(e)!;
        set => Table.Set(e, value);
    }

    public bool Has(Entity e) => Table.Has(e);

    public bool TryGet(Entity e, out T value)
    {
        if (Table.TryGet(e, out var v))
        {
            value = (T)v!;
            return true;
        }
        value = default!;
        return false;
    }

    public void Remove(Entity e) => Table.Remove(e);

    /// <summary>Number of live entities that have this component.</summary>
    public int Count => Table.LiveCount;

    public IEnumerator<(Entity Entity, T Value)> GetEnumerator()
    {
        // The live map is immutable, so writing to the table while enumerating it is safe and needs no copy.
        var live = Table.Live;
        Table.Observer?.Enumerated(Table);
        foreach (var (id, value) in live)
            yield return (new Entity(id), (T)value!);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// An event channel. <see cref="Emit"/> is a write; enumeration and <see cref="Count"/> are reads.
/// The runtime clears all events at the end of each frame.
/// </summary>
public sealed class Event<T> : IEnumerable<T>
{
    public EventQueue Queue { get; }

    public Event(EventQueue queue) => Queue = queue;

    /// <summary>Sends a message. Every listener that reads this event sees it later in the same frame; events are cleared at the end of the frame.</summary>
    public void Emit(T item) => Queue.Add(item);

    public int Count => Queue.Count;

    public IEnumerator<T> GetEnumerator()
    {
        foreach (var item in Queue.Items.ToArray())
            yield return (T)item!;
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Marks a per-entity listener parameter that reads the previous frame's component value.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class PreviousAttribute : Attribute;
