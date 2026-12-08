using System.Collections.Immutable;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Runtime;

/// <summary>
/// All program state: globals and component tables. It lives in the host, outside the compiled assembly, so a hot reload
/// keeps it. A compiled program attaches to it through the generated <c>__Bind</c>, which calls the
/// <see cref="IProgramState"/> members below.
/// </summary>
public sealed class StateStore : IProgramState
{
    public sealed class GlobalSlot(IGlobal cell, Type type, string typeName)
    {
        public IGlobal Cell { get; set; } = cell;
        public Type Type { get; set; } = type;
        public string TypeName { get; set; } = typeName;
    }

    public sealed class TableSlot(ComponentTable table, string typeName)
    {
        public ComponentTable Table { get; set; } = table;
        public string TypeName { get; set; } = typeName;
    }

    private readonly Dictionary<string, GlobalSlot> _globals = new(StringComparer.Ordinal);
    private readonly Dictionary<string, TableSlot> _tables = new(StringComparer.Ordinal);

    private HashSet<string>? _bound;
    private readonly List<RippleDiagnostic> _bindDiagnostics = [];
    private readonly List<string> _initialized = [];

    public EntityStore Entities { get; } = new();

    public IReadOnlyDictionary<string, GlobalSlot> Globals => _globals;
    public IReadOnlyDictionary<string, TableSlot> Tables => _tables;

    /// <summary>Receives the writes of the running function: set on every cell, old and new, when it binds.</summary>
    public IWriteSink? Sink { get; set; }

    /// <summary>Globals the last bind created or reinitialized (TRIGGERS_SPEC 3.2: they count as written and changed).</summary>
    public IReadOnlyList<string> Initialized => _initialized;

    // ------------------------------------------------------------------ binding

    /// <summary>Starts attaching a (new) compiled program. Returns diagnostics via <see cref="EndBind"/>.</summary>
    public void BeginBind()
    {
        _bound = new HashSet<string>(StringComparer.Ordinal);
        _bindDiagnostics.Clear();
        _initialized.Clear();
    }

    /// <summary>Abandons a failed bind without dropping any state.</summary>
    public void AbortBind() => _bound = null;

    /// <summary>Finishes binding: drops variables the new program no longer declares.</summary>
    public IReadOnlyList<RippleDiagnostic> EndBind()
    {
        HashSet<string> bound = _bound ?? throw new InvalidOperationException("EndBind without BeginBind.");
        foreach (string? name in _globals.Keys.Where(k => !bound.Contains(k)).ToList()) _globals.Remove(name);
        foreach (string? name in _tables.Keys.Where(k => !bound.Contains(k)).ToList()) _tables.Remove(name);
        _bound = null;
        return _bindDiagnostics.ToList();
    }

    public GlobalVar<T> Global<T>(string name, string typeName, Func<T> initialValue)
    {
        _bound?.Add(name);
        if (_globals.TryGetValue(name, out GlobalSlot? slot))
        {
            if (slot.TypeName == typeName)
            {
                if (slot.Cell is GlobalVar<T> same) return same;
                if (ValueMigrator.TryConvert(slot.Cell.Committed, typeof(T), out object? migrated))
                {
                    GlobalVar<T> cell = new GlobalVar<T>(name, (T)migrated!) { Sink = Sink };
                    slot.Cell = cell;
                    slot.Type = typeof(T);
                    return cell;
                }
                Warn(name, $"Global '{name}' could not be carried over to the reloaded program; it was reinitialized.");
            }
            else
            {
                Warn(name, $"Global '{name}' changed type from {Short(slot.TypeName)} to {Short(typeName)}; it was reinitialized.");
            }
        }

        GlobalVar<T> fresh = new GlobalVar<T>(name, initialValue()) { Sink = Sink };
        _globals[name] = new GlobalSlot(fresh, typeof(T), typeName);
        _initialized.Add(name);
        return fresh;
    }

    public ComponentTable Table(string name, Type valueType, string typeName)
    {
        _bound?.Add(name);
        if (_tables.TryGetValue(name, out TableSlot? slot))
        {
            if (slot.TypeName == typeName)
            {
                if (slot.Table.ValueType == valueType) return slot.Table;
                if (MigrateEntries(slot.Table.SnapshotLive(), valueType, out List<KeyValuePair<int, object?>>? live) &&
                    MigrateEntries(slot.Table.SnapshotPending(), valueType, out List<KeyValuePair<int, object?>>? pending))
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

        ComponentTable table = new ComponentTable(name, valueType, Entities) { Sink = Sink };
        _tables[name] = new TableSlot(table, typeName);
        return table;
    }

    private static bool MigrateEntries(KeyValuePair<int, object?>[] entries, Type valueType, out List<KeyValuePair<int, object?>> result)
    {
        result = [];
        foreach ((int id, object? value) in entries)
        {
            if (!ValueMigrator.TryConvert(value, valueType, out object? converted)) return false;
            result.Add(KeyValuePair.Create(id, converted));
        }
        return true;
    }

    private void Warn(string name, string message) =>
        _bindDiagnostics.Add(new RippleDiagnostic(Severity.Warning, Codes.TypeChangedOnReload, message, name));

    private static string Short(string typeName) => typeName.Replace("global::", "").Replace("RippleProgram.", "");

    /// <summary>
    /// Moves variables to new names (a rename in the editor) before the renamed program binds, so it finds their values
    /// under the new names instead of reinitializing them.
    /// </summary>
    public void Rename(IReadOnlyDictionary<string, string> renames)
    {
        foreach ((string? from, string? to) in renames)
        {
            if (from == to) continue;
            Move(_globals, from, to);
            Move(_tables, from, to);
        }

        static void Move<T>(Dictionary<string, T> slots, string from, string to)
        {
            if (slots.Remove(from, out T? value) && !slots.ContainsKey(to)) slots[to] = value;
        }
    }

    /// <summary>Forgets every function's own writes (between invocations).</summary>
    public void ClearOwnWrites()
    {
        foreach (GlobalSlot slot in _globals.Values) slot.Cell.ClearOwn();
        foreach (TableSlot slot in _tables.Values) slot.Table.ClearOwn();
    }

    // ------------------------------------------------------------------ history snapshots (HISTORY_SPEC H2)

    /// <summary>
    /// The store's contents at an instant boundary: references only, since values and live maps are immutable. Nothing may be
    /// pending: spawns are applied at the end of every instant.
    /// </summary>
    internal (StateSnapshot.GlobalValue[] Globals, StateSnapshot.TableValue[] Tables, EntitySnapshot Entities) Capture()
    {
        StateSnapshot.GlobalValue[] globals = new StateSnapshot.GlobalValue[_globals.Count];
        int i = 0;
        foreach ((string? name, GlobalSlot? slot) in _globals) globals[i++] = new(name, slot.Cell.Committed, slot.Type, slot.TypeName);
        StateSnapshot.TableValue[] tables = new StateSnapshot.TableValue[_tables.Count];
        i = 0;
        foreach ((string? name, TableSlot? slot) in _tables)
        {
            if (slot.Table.PendingCount > 0)
                throw new InvalidOperationException($"Component '{name}' has pending values outside an instant; snapshots are taken at instant boundaries.");
            tables[i++] = new(name, slot.Table.Live, slot.Table.Version, slot.Table.ValueType, slot.TypeName);
        }
        return (globals, tables, Entities.Capture());
    }

    /// <summary>
    /// Puts a snapshot's values back into the existing slots. Only valid when the snapshot was taken under the program that
    /// is attached now: its values have the types the current slots expect, and the set of variables is the same.
    /// </summary>
    internal void RestoreInPlace(StateSnapshot snapshot)
    {
        foreach (StateSnapshot.GlobalValue g in snapshot.Globals)
            if (_globals.TryGetValue(g.Name, out GlobalSlot? slot)) { slot.Cell.Committed = g.Value; slot.Cell.ClearOwn(); }
        foreach (StateSnapshot.TableValue t in snapshot.Tables)
            if (_tables.TryGetValue(t.Name, out TableSlot? slot)) slot.Table.Restore(t.Live, t.Version);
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
        foreach (StateSnapshot.GlobalValue g in snapshot.Globals)
        {
            IGlobal cell = (IGlobal)Activator.CreateInstance(typeof(GlobalVar<>).MakeGenericType(g.Type), g.Name, g.Value)!;
            cell.Sink = Sink;
            _globals[g.Name] = new GlobalSlot(cell, g.Type, g.TypeName);
        }
        _tables.Clear();
        foreach (StateSnapshot.TableValue t in snapshot.Tables)
        {
            ComponentTable table = new ComponentTable(t.Name, t.ValueType, Entities) { Sink = Sink };
            table.Restore(t.Live, t.Version);
            _tables[t.Name] = new TableSlot(table, t.TypeName);
        }
        Entities.Restore(snapshot.Entities);
    }

    // ------------------------------------------------------------------ queries and the end of an instant

    /// <summary>Live entities (as of the start of the instant) that have every one of the tables.</summary>
    public IReadOnlyList<Entity> Query(params ComponentTable[] tables)
    {
        if (tables.Length == 0) return [];
        ComponentTable smallest = tables.MinBy(t => t.LiveCount)!;
        List<Entity> result = new List<Entity>();
        foreach (int id in smallest.LiveIds)
        {
            bool all = true;
            foreach (ComponentTable t in tables)
                if (!t.HasLive(id)) { all = false; break; }
            if (all) result.Add(new Entity(id));
        }
        return result;
    }

    /// <summary>A component value a spawned entity received: its first write, delivered as a happening next instant.</summary>
    public sealed record Spawned(string Component, int Entity, object? Value);

    /// <summary>
    /// Applies buffered spawns, destroys and removals to the entity store and every table. Returns the values spawned entities
    /// were initialized with (TRIGGERS_SPEC 3.2: they count as written and changed for that entity next instant).
    /// </summary>
    public IReadOnlyList<Spawned> ApplyStructuralChanges()
    {
        EntityStore.StructuralChanges changes = Entities.ApplyStructuralChanges();
        LastSpawned = changes.Spawned.Count;
        LastDestroyed = changes.Destroyed.Count;
        List<Spawned> spawned = new List<Spawned>();
        List<string> lost = new List<string>();
        foreach ((string? name, TableSlot? slot) in _tables)
        {
            bool removed = slot.Table.ApplyRemovals();
            foreach (int id in changes.Destroyed) removed |= slot.Table.Purge(id);
            if (removed) lost.Add(name);
            foreach (int id in changes.Spawned)
            {
                KeyValuePair<int, object?> pending = slot.Table.SnapshotPending().FirstOrDefault(p => p.Key == id);
                if (slot.Table.Promote(id)) spawned.Add(new Spawned(name, id, pending.Value));
            }
        }
        LastMembershipChanged = lost;
        return spawned;
    }

    /// <summary>Tables that lost entries in the last <see cref="ApplyStructuralChanges"/> (destroyed entities, removed components).</summary>
    public IReadOnlyList<string> LastMembershipChanged { get; private set; } = [];

    /// <summary>Entities spawned and destroyed by the last <see cref="ApplyStructuralChanges"/>.</summary>
    public int LastSpawned { get; private set; }

    public int LastDestroyed { get; private set; }
}
