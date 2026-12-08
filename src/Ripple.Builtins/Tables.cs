using System.Collections;
using System.Collections.Immutable;

namespace Ripple.Builtins;

/// <summary>Answers questions about entity lifetime. Implemented by the runtime's entity store.</summary>
public interface IEntityStatus
{
    /// <summary>The entity exists and is visible to queries.</summary>
    bool IsLive(int id);

    /// <summary>The entity was spawned this instant; it becomes live at the end of the instant.</summary>
    bool IsPendingSpawn(int id);
}

/// <summary>
/// Untyped storage behind a <see cref="Component{T}"/>: one variable per entity (TRIGGERS_SPEC 3.1). It lives in the host,
/// outside the compiled program, so values survive hot reloads.
/// <list type="bullet">
/// <item>Committed values (an immutable map, so a snapshot is a reference copy) are what every function reads this
/// instant.</item>
/// <item>The running function's own writes overlay them for that function only.</item>
/// <item>Values written to entities spawned this instant wait in a pending area: the entity does not exist yet, so those
/// writes trigger nothing until the next instant.</item>
/// </list>
/// </summary>
public sealed class ComponentTable : IVariable
{
    private ImmutableSortedDictionary<int, object?> _live = ImmutableSortedDictionary<int, object?>.Empty;
    private readonly Dictionary<int, object?> _own = new();
    private readonly Dictionary<int, object?> _pending = new();
    private readonly HashSet<int> _removed = new();
    private readonly IEntityStatus _entities;

    public string Name { get; }
    public Type ValueType { get; private set; }

    /// <summary>Incremented on every committed change.</summary>
    public long Version { get; private set; }

    /// <summary>Receives the writes of the running function (null outside instants).</summary>
    public IWriteSink? Sink { get; set; }

    public ComponentTable(string name, Type valueType, IEntityStatus entities)
    {
        Name = name;
        ValueType = valueType;
        _entities = entities;
    }

    public int LiveCount => _live.Count;

    public IEnumerable<int> LiveIds => _live.Keys;

    /// <summary>The committed values (entity id → value), in id order. Immutable: later writes do not change it.</summary>
    public ImmutableSortedDictionary<int, object?> Live => _live;

    /// <summary>Values set on entities spawned this instant (empty between instants).</summary>
    public int PendingCount => _pending.Count;

    public bool Has(Entity e) => TryGet(e, out _);

    public bool HasLive(int id) => _live.ContainsKey(id);

    /// <summary>
    /// The value the running code sees: its own write, else (while a definition is evaluated) the settled value, else the
    /// start of the instant, else a just-spawned entity's initial value.
    /// </summary>
    public bool TryGet(Entity e, out object? value)
    {
        if (_own.TryGetValue(e.Id, out value)) return true;
        if (Sink is { ReadsSettled: true } sink && sink.TrySettled(this, e.Id, out value)) return true;
        return _live.TryGetValue(e.Id, out value) || _pending.TryGetValue(e.Id, out value);
    }

    public object? Get(Entity e)
    {
        if (TryGet(e, out object? value)) return value;
        throw new KeyNotFoundException($"Entity {e} has no '{Name}' component.");
    }

    /// <summary>A write that sets one entity's entry. On an entity spawned this instant it only initializes it.</summary>
    public void Set(Entity e, object? value)
    {
        if (_entities.IsPendingSpawn(e.Id))
        {
            _pending[e.Id] = value;
            return;
        }
        if (!_entities.IsLive(e.Id)) throw new InvalidOperationException($"Cannot set '{Name}' on entity {e}: it does not exist.");
        object? old = TryGet(e, out object? before) ? before : null;
        _own[e.Id] = value;
        Sink?.Set(this, e.Id, old, value);
    }

    /// <summary>A write that adds to one entity's entry: <paramref name="apply"/> adds the same amount to any value.</summary>
    public void Add(Entity e, object? value, Func<object?, object?> apply)
    {
        if (_entities.IsPendingSpawn(e.Id))
        {
            _pending[e.Id] = value;
            return;
        }
        if (!_entities.IsLive(e.Id)) throw new InvalidOperationException($"Cannot add to '{Name}' on entity {e}: it does not exist.");
        object? old = TryGet(e, out object? before) ? before : null;
        _own[e.Id] = value;
        Sink?.Add(this, e.Id, old, value, apply);
    }

    /// <summary>Removes the entity's entry at the end of the instant (it triggers nothing).</summary>
    public bool Remove(Entity e)
    {
        if (_pending.Remove(e.Id)) return true;
        if (!_live.ContainsKey(e.Id)) return false;
        _removed.Add(e.Id);
        return true;
    }

    /// <summary>
    /// The entries as the running function sees them: committed values, overlaid with its own writes, in entity-id order.
    /// </summary>
    public IEnumerable<KeyValuePair<int, object?>> Entries()
    {
        ImmutableSortedDictionary<int, object?> live = _live;
        if (Sink is { ReadsSettled: true } sink)
        {
            List<KeyValuePair<int, object?>> settled = sink.SettledEntries(this).ToList();
            if (settled.Count > 0) return live.SetItems(settled);
        }
        if (_own.Count == 0) return live;
        return OverlaidEntries(live);
    }

    private IEnumerable<KeyValuePair<int, object?>> OverlaidEntries(ImmutableSortedDictionary<int, object?> live)
    {
        foreach ((int id, object? value) in live)
            yield return KeyValuePair.Create(id, _own.TryGetValue(id, out object? own) ? own : value);
    }

    /// <summary>Live entries in entity-id order, copied into an array.</summary>
    public KeyValuePair<int, object?>[] SnapshotLive() => _live.ToArray();

    // ---- Host-side operations (not reachable from Ripple programs) ----

    /// <summary>Forgets the running function's own writes (between invocations).</summary>
    public void ClearOwn() => _own.Clear();

    /// <summary>Commits settled values (entity id → value) at the end of an instant.</summary>
    public void Commit(IEnumerable<KeyValuePair<int, object?>> settled)
    {
        bool any = false;
        ImmutableSortedDictionary<int, object?>.Builder builder = _live.ToBuilder();
        foreach ((int id, object? value) in settled)
        {
            if (!_entities.IsLive(id)) continue; // destroyed meanwhile
            builder[id] = value;
            any = true;
        }
        if (!any) return;
        _live = builder.ToImmutable();
        Version++;
    }

    /// <summary>The values set on entities spawned this instant, and those entries removed; both are applied at the end of the instant.</summary>
    public KeyValuePair<int, object?>[] SnapshotPending() => _pending.ToArray();

    /// <summary>Moves a spawned entity's pending value into the live set. Returns whether it had one.</summary>
    public bool Promote(int id)
    {
        if (!_pending.Remove(id, out object? value)) return false;
        _live = _live.SetItem(id, value);
        Version++;
        return true;
    }

    /// <summary>Removes an entity entirely (end-of-instant destroy).</summary>
    public bool Purge(int id)
    {
        bool removed = _pending.Remove(id) | _own.Remove(id);
        if (_live.ContainsKey(id))
        {
            _live = _live.Remove(id);
            removed = true;
        }
        _removed.Remove(id);
        if (removed) Version++;
        return removed;
    }

    /// <summary>Applies removals requested this instant.</summary>
    public bool ApplyRemovals()
    {
        if (_removed.Count == 0) return false;
        _live = _live.RemoveRange(_removed);
        _removed.Clear();
        Version++;
        return true;
    }

    /// <summary>Replaces live contents (used for state migration).</summary>
    public void ReplaceLive(IEnumerable<KeyValuePair<int, object?>> entries, Type? newValueType = null) =>
        ReplaceLive(ImmutableSortedDictionary.CreateRange(entries), newValueType);

    /// <summary>Replaces live contents with an existing map: no copy.</summary>
    public void ReplaceLive(ImmutableSortedDictionary<int, object?> live, Type? newValueType = null)
    {
        _live = live;
        if (newValueType is not null) ValueType = newValueType;
        Version++;
    }

    /// <summary>Puts back the live values and version a history snapshot recorded; nothing is pending at an instant boundary.</summary>
    public void Restore(ImmutableSortedDictionary<int, object?> live, long version)
    {
        _live = live;
        _pending.Clear();
        _own.Clear();
        _removed.Clear();
        Version = version;
    }

    public void ReplacePending(IEnumerable<KeyValuePair<int, object?>> entries)
    {
        _pending.Clear();
        foreach ((int k, object? v) in entries) _pending[k] = v;
    }

    /// <summary>Host-side write between instants: changes the committed value directly (debug/test API).</summary>
    public void SetLiveDirect(int id, object? value)
    {
        _live = _live.SetItem(id, value);
        Version++;
    }
}

/// <summary>
/// A component table: maps <see cref="Entity"/> to a value of type <typeparamref name="T"/>. Indexer reads, <see cref="Has"/>,
/// <see cref="TryGet"/>, <see cref="Count"/> and enumeration are reads; indexer writes, <see cref="Add{TAmount}"/> and
/// <see cref="Remove"/> are writes.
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
        if (Table.TryGet(e, out object? v))
        {
            value = (T)v!;
            return true;
        }
        value = default!;
        return false;
    }

    /// <summary>A write that adds to one entity's entry (the compiler rewrites <c>X[e] += a</c> to this).</summary>
    public T Add<TAmount>(Entity e, TAmount amount, Func<T, TAmount, T> op)
    {
        T? value = op(this[e], amount);
        Table.Add(e, value, v => op((T)v!, amount));
        return value;
    }

    public void Remove(Entity e) => Table.Remove(e);

    /// <summary>Number of live entities that have this component.</summary>
    public int Count => Table.LiveCount;

    public IEnumerator<(Entity Entity, T Value)> GetEnumerator()
    {
        foreach ((int id, object? value) in Table.Entries())
            yield return (new Entity(id), (T)value!);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>No longer needed: per-entity parameters read the start of the instant already. Kept so the analyzer can say so.</summary>
[AttributeUsage(AttributeTargets.Parameter)]
public sealed class PreviousAttribute : Attribute;

/// <summary>
/// An input of the program: a variable the host (the world the program runs in: a game engine, a network host, a tool)
/// writes before an instant, and the program only reads and triggers on. Its writes are recorded with the frame, so history,
/// replays cover what the host said. Programs declare their own inputs, of their own types.
/// </summary>
[AttributeUsage(AttributeTargets.Field)]
public sealed class InputAttribute : Attribute;

/// <summary>
/// An output of the program: a variable (state or defined) the host reads after an instant, to draw it, send it or act on
/// it. A network host replicates outputs to its clients.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property | AttributeTargets.Method)]
public sealed class OutputAttribute : Attribute;

/// <summary>
/// A watch: a <c>bool</c> variable (usually a definition, e.g. <c>[Watch] bool Stuck => ...;</c>) the runtime keeps an eye on.
/// Live play pauses on the frame it becomes true, so you land on the moment something went wrong with the whole history
/// before it. The editor adds and removes watches as fragments of their own.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class WatchAttribute : Attribute;

/// <summary>
/// A view: a <c>string</c> variable (usually a definition, e.g. <c>[View] string MapView => ...;</c>) holding SVG markup that
/// draws some of the program's state, such as a map with its units or a chart. The editor shows it, live and at any recorded
/// frame, so each program gets the picture it needs while Ripple stays generic. Scripts and event handlers are stripped.
/// </summary>
[AttributeUsage(AttributeTargets.Field | AttributeTargets.Property)]
public sealed class ViewAttribute : Attribute;
