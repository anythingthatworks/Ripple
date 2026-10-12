using System.Runtime.CompilerServices;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Runtime;

/// <summary>
/// All program state: globals, component tables, event queues and previous-frame snapshots.
/// It lives in the host, outside the compiled assembly, so a hot reload keeps it (section 5.7).
/// A compiled program attaches to it through the generated <c>__Bind</c>, which calls the
/// <see cref="IProgramState"/> members below.
/// </summary>
public sealed class StateStore : IProgramState
{
    public sealed class GlobalSlot(IStrongBox box, Type type, string typeName)
    {
        public IStrongBox Box { get; set; } = box;
        public Type Type { get; set; } = type;
        public string TypeName { get; set; } = typeName;
    }

    public sealed class TableSlot(ComponentTable table, string typeName)
    {
        public ComponentTable Table { get; set; } = table;
        public string TypeName { get; set; } = typeName;
    }

    public sealed class EventSlot(EventQueue queue, string typeName)
    {
        public EventQueue Queue { get; set; } = queue;
        public string TypeName { get; set; } = typeName;
    }

    private readonly Dictionary<string, GlobalSlot> _globals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TableSlot> _tables = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EventSlot> _events = new(StringComparer.Ordinal);

    private readonly Dictionary<string, object?> _previousGlobals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ComponentTable> _previousTables = new(StringComparer.Ordinal);
    private readonly Dictionary<string, EventQueue> _previousEvents = new(StringComparer.Ordinal);

    private HashSet<string>? _bound;
    private readonly List<RippleDiagnostic> _bindDiagnostics = [];

    public EntityStore Entities { get; } = new();

    public IReadOnlyDictionary<string, GlobalSlot> Globals => _globals;
    public IReadOnlyDictionary<string, TableSlot> Tables => _tables;
    public IReadOnlyDictionary<string, EventSlot> EventQueues => _events;

    // ------------------------------------------------------------------ binding

    /// <summary>Starts attaching a (new) compiled program. Returns diagnostics via <see cref="EndBind"/>.</summary>
    public void BeginBind()
    {
        _bound = new HashSet<string>(StringComparer.Ordinal);
        _bindDiagnostics.Clear();
    }

    /// <summary>Abandons a failed bind without dropping any state.</summary>
    public void AbortBind() => _bound = null;

    /// <summary>Finishes binding: drops variables the new program no longer declares.</summary>
    public IReadOnlyList<RippleDiagnostic> EndBind()
    {
        var bound = _bound ?? throw new InvalidOperationException("EndBind without BeginBind.");
        foreach (var name in _globals.Keys.Where(k => !bound.Contains(k)).ToList()) { _globals.Remove(name); _previousGlobals.Remove(name); }
        foreach (var name in _tables.Keys.Where(k => !bound.Contains(k)).ToList()) { _tables.Remove(name); _previousTables.Remove(name); }
        foreach (var name in _events.Keys.Where(k => !bound.Contains(k)).ToList()) { _events.Remove(name); _previousEvents.Remove(name); }
        _bound = null;
        return _bindDiagnostics.ToList();
    }

    public StrongBox<T> Global<T>(string name, string typeName, Func<T> initialValue)
    {
        _bound?.Add(name);
        if (_globals.TryGetValue(name, out var slot))
        {
            if (slot.TypeName == typeName)
            {
                if (slot.Box is StrongBox<T> same) return same;
                if (ValueMigrator.TryConvert(slot.Box.Value, typeof(T), out var migrated))
                {
                    var box = new StrongBox<T>((T)migrated!);
                    slot.Box = box;
                    slot.Type = typeof(T);
                    return box;
                }
                Warn(name, $"Global '{name}' could not be carried over to the reloaded program; it was reinitialized.");
            }
            else
            {
                Warn(name, $"Global '{name}' changed type from {Short(slot.TypeName)} to {Short(typeName)}; it was reinitialized.");
            }
        }

        var fresh = new StrongBox<T>(initialValue());
        _globals[name] = new GlobalSlot(fresh, typeof(T), typeName);
        return fresh;
    }

    public ComponentTable Table(string name, Type valueType, string typeName)
    {
        _bound?.Add(name);
        if (_tables.TryGetValue(name, out var slot))
        {
            if (slot.TypeName == typeName)
            {
                if (slot.Table.ValueType == valueType) return slot.Table;
                if (MigrateEntries(slot.Table.SnapshotLive(), valueType, out var live) &&
                    MigrateEntries(slot.Table.SnapshotPending(), valueType, out var pending))
                {
                    slot.Table.ReplaceLive(live, valueType);
                    slot.Table.ReplacePending(pending);
                    return slot.Table;
                }
                Warn(name, $"Component '{name}' could not be carried over to the reloaded program; it was cleared.");
            }
            else
            {
                Warn(name, $"Component '{name}' changed type from {Short(slot.TypeName)} to {Short(typeName)}; it was cleared.");
            }
        }

        var table = new ComponentTable(name, valueType, Entities);
        _tables[name] = new TableSlot(table, typeName);
        _previousTables.Remove(name);
        return table;
    }

    public EventQueue Events(string name, Type valueType, string typeName)
    {
        _bound?.Add(name);
        if (_events.TryGetValue(name, out var slot) && slot.TypeName == typeName && slot.Queue.ValueType == valueType)
            return slot.Queue;
        var queue = new EventQueue(name, valueType);
        _events[name] = new EventSlot(queue, typeName);
        _previousEvents.Remove(name);
        return queue;
    }

    private static bool MigrateEntries(KeyValuePair<int, object?>[] entries, Type valueType, out List<KeyValuePair<int, object?>> result)
    {
        result = [];
        foreach (var (id, value) in entries)
        {
            if (!ValueMigrator.TryConvert(value, valueType, out var converted)) return false;
            result.Add(KeyValuePair.Create(id, converted));
        }
        return true;
    }

    private void Warn(string name, string message) =>
        _bindDiagnostics.Add(new RippleDiagnostic(Severity.Warning, Codes.TypeChangedOnReload, message, name));

    private static string Short(string typeName) => typeName.Replace("global::", "").Replace("RippleProgram.", "");

    /// <summary>
    /// Moves variables to new names (a rename in the editor) before the renamed program binds, so it finds their values,
    /// tables, event queues and previous-frame snapshots under the new names instead of reinitializing them.
    /// </summary>
    public void Rename(IReadOnlyDictionary<string, string> renames)
    {
        foreach (var (from, to) in renames)
        {
            if (from == to) continue;
            Move(_globals, from, to);
            Move(_tables, from, to);
            Move(_events, from, to);
            Move(_previousGlobals, from, to);
            Move(_previousTables, from, to);
            Move(_previousEvents, from, to);
        }

        static void Move<T>(Dictionary<string, T> slots, string from, string to)
        {
            if (slots.Remove(from, out var value) && !slots.ContainsKey(to)) slots[to] = value;
        }
    }

    // ------------------------------------------------------------------ history snapshots (HISTORY_SPEC H2)

    /// <summary>
    /// The store's contents at a frame boundary: references only, since values and live maps are immutable. Nothing may be
    /// pending: spawns are applied and events cleared at the end of every frame.
    /// </summary>
    internal (StateSnapshot.GlobalValue[] Globals, StateSnapshot.TableValue[] Tables, StateSnapshot.EventShape[] Events,
        Dictionary<string, object?> PreviousGlobals, Dictionary<string, System.Collections.Immutable.ImmutableSortedDictionary<int, object?>> PreviousTables,
        Dictionary<string, object?[]> PreviousEvents, EntitySnapshot Entities) Capture()
    {
        var globals = new StateSnapshot.GlobalValue[_globals.Count];
        var i = 0;
        foreach (var (name, slot) in _globals) globals[i++] = new(name, slot.Box.Value, slot.Type, slot.TypeName);
        var tables = new StateSnapshot.TableValue[_tables.Count];
        i = 0;
        foreach (var (name, slot) in _tables)
        {
            if (slot.Table.PendingCount > 0)
                throw new InvalidOperationException($"Component '{name}' has pending values outside a frame; snapshots are taken at frame boundaries.");
            tables[i++] = new(name, slot.Table.Live, slot.Table.Version, slot.Table.ValueType, slot.TypeName);
        }
        var events = new StateSnapshot.EventShape[_events.Count];
        i = 0;
        foreach (var (name, slot) in _events) events[i++] = new(name, slot.Queue.ValueType, slot.TypeName);

        var previousTables = new Dictionary<string, System.Collections.Immutable.ImmutableSortedDictionary<int, object?>>(_previousTables.Count, StringComparer.Ordinal);
        foreach (var (name, table) in _previousTables) previousTables[name] = table.Live;
        var previousEvents = new Dictionary<string, object?[]>(_previousEvents.Count, StringComparer.Ordinal);
        foreach (var (name, queue) in _previousEvents) previousEvents[name] = queue.Count == 0 ? [] : [.. queue.Items];
        return (globals, tables, events, new Dictionary<string, object?>(_previousGlobals, StringComparer.Ordinal), previousTables, previousEvents, Entities.Capture());
    }

    /// <summary>
    /// Puts a snapshot's values back into the existing slots. Only valid when the snapshot was taken under the program that
    /// is attached now: its values have the types the current slots expect, and the set of variables is the same.
    /// </summary>
    internal void RestoreInPlace(StateSnapshot snapshot)
    {
        foreach (var g in snapshot.Globals)
            if (_globals.TryGetValue(g.Name, out var slot)) slot.Box.Value = g.Value;
        foreach (var t in snapshot.Tables)
            if (_tables.TryGetValue(t.Name, out var slot)) slot.Table.Restore(t.Live, t.Version);
        foreach (var slot in _events.Values) slot.Queue.Clear();
        RestorePrevious(snapshot);
        Entities.Restore(snapshot.Entities);
    }

    /// <summary>
    /// Replaces the store's contents with a snapshot taken under another program, keeping the snapshot's own types. The
    /// current program then re-binds (<see cref="BeginBind"/>), which migrates, initializes, drops and reinitializes exactly
    /// as a hot reload does.
    /// </summary>
    internal void ReplaceWith(StateSnapshot snapshot)
    {
        _globals.Clear();
        foreach (var g in snapshot.Globals)
        {
            var box = (IStrongBox)Activator.CreateInstance(typeof(StrongBox<>).MakeGenericType(g.Type), g.Value)!;
            _globals[g.Name] = new GlobalSlot(box, g.Type, g.TypeName);
        }
        _tables.Clear();
        foreach (var t in snapshot.Tables)
        {
            var table = new ComponentTable(t.Name, t.ValueType, Entities);
            table.Restore(t.Live, t.Version);
            _tables[t.Name] = new TableSlot(table, t.TypeName);
        }
        _events.Clear();
        foreach (var e in snapshot.Events) _events[e.Name] = new EventSlot(new EventQueue(e.Name, e.ValueType), e.TypeName);
        _previousTables.Clear();
        _previousEvents.Clear();
        RestorePrevious(snapshot);
        Entities.Restore(snapshot.Entities);
    }

    private void RestorePrevious(StateSnapshot snapshot)
    {
        _previousGlobals.Clear();
        foreach (var (name, value) in snapshot.PreviousGlobals) _previousGlobals[name] = value;
        foreach (var name in _previousTables.Keys.Where(n => !snapshot.PreviousTables.ContainsKey(n)).ToList()) _previousTables.Remove(name);
        foreach (var (name, live) in snapshot.PreviousTables)
        {
            if (!_previousTables.TryGetValue(name, out var table))
            {
                if (!_tables.TryGetValue(name, out var current)) continue;
                _previousTables[name] = table = new ComponentTable(name, current.Table.ValueType, Entities, readOnly: true);
            }
            table.Restore(live, 0);
        }
        foreach (var name in _previousEvents.Keys.Where(n => !snapshot.PreviousEvents.ContainsKey(n)).ToList()) _previousEvents[name].Clear();
        foreach (var (name, items) in snapshot.PreviousEvents)
        {
            if (!_previousEvents.ContainsKey(name) && !_events.ContainsKey(name)) continue;
            PreviousEvents(name).ReplaceAll(items);
        }
    }

    // ------------------------------------------------------------------ previous-frame snapshots

    public object? PreviousGlobal(string name) =>
        _previousGlobals.TryGetValue(name, out var v) ? v : _globals.TryGetValue(name, out var slot) ? slot.Box.Value : null;

    public ComponentTable PreviousTable(string name)
    {
        if (!_previousTables.TryGetValue(name, out var table))
        {
            var current = _tables[name].Table;
            table = new ComponentTable(name, current.ValueType, Entities, readOnly: true);
            table.ReplaceLive(current.Live);
            _previousTables[name] = table;
        }
        return table;
    }

    public EventQueue PreviousEvents(string name)
    {
        if (!_previousEvents.TryGetValue(name, out var queue))
        {
            var current = _events[name].Queue;
            queue = new EventQueue(name, current.ValueType, readOnly: true);
            _previousEvents[name] = queue;
        }
        return queue;
    }

    /// <summary>Copies the current value of each named variable into its previous-frame snapshot.</summary>
    public void SnapshotPrevious(IEnumerable<string> names)
    {
        foreach (var name in names)
        {
            if (_globals.TryGetValue(name, out var g)) _previousGlobals[name] = g.Box.Value;
            else if (_tables.TryGetValue(name, out var t))
            {
                var prev = PreviousTable(name);
                prev.ReplaceLive(t.Table.Live, t.Table.ValueType);
            }
            else if (_events.TryGetValue(name, out var e))
            {
                PreviousEvents(name).ReplaceAll(e.Queue.Items);
            }
        }
    }

    /// <summary>Drops all snapshots (used after a reload, when snapshot values may have old-assembly types).</summary>
    public void ClearPreviousGlobals() => _previousGlobals.Clear();

    // ------------------------------------------------------------------ queries and frame end

    public IReadOnlyList<Entity> Query(params ComponentTable[] tables)
    {
        if (tables.Length == 0) return [];
        var smallest = tables.MinBy(t => t.LiveCount)!;
        var result = new List<Entity>();
        foreach (var id in smallest.LiveIds)
        {
            var all = true;
            foreach (var t in tables)
                if (!t.HasLive(id)) { all = false; break; }
            if (all) result.Add(new Entity(id));
        }
        return result;
    }

    /// <summary>
    /// Applies buffered spawns/destroys to the entity store and every table. Returns the names of
    /// tables whose contents changed as a result.
    /// </summary>
    public IReadOnlySet<string> ApplyStructuralChanges()
    {
        var changes = Entities.ApplyStructuralChanges();
        LastSpawned = changes.Spawned.Count;
        LastDestroyed = changes.Destroyed.Count;
        var changed = new HashSet<string>(StringComparer.Ordinal);
        if (!changes.Any) return changed;
        foreach (var (name, slot) in _tables)
        {
            var any = false;
            foreach (var id in changes.Destroyed) any |= slot.Table.Purge(id);
            foreach (var id in changes.Spawned) any |= slot.Table.Promote(id);
            if (any) changed.Add(name);
        }
        changed.Add(BuiltinNames.Entities);
        return changed;
    }

    /// <summary>Entities spawned and destroyed by the last <see cref="ApplyStructuralChanges"/>.</summary>
    public int LastSpawned { get; private set; }

    public int LastDestroyed { get; private set; }

    public void ClearEvents()
    {
        foreach (var slot in _events.Values) slot.Queue.Clear();
    }
}
