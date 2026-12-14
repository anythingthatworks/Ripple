using System.Text.Json.Nodes;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Runtime;

/// <summary>
/// Host-side access to program state between frames, for tests, the CLI and the editor. Writes made
/// here take effect immediately (they bypass spawn buffering) and count as changes for the next frame.
/// They are recorded on the tape as host edits, so replays apply them again (HISTORY_SPEC H2).
/// </summary>
public sealed partial class RippleRuntime
{
    public object? GetGlobal(string name)
    {
        lock (Sync) return State.Globals.TryGetValue(name, out StateStore.GlobalSlot? slot) ? slot.Cell.Committed : throw new KeyNotFoundException($"No global '{name}'.");
    }

    public T GetGlobal<T>(string name) => (T)GetGlobal(name)!;

    public void SetGlobal(string name, object? value)
    {
        lock (Sync)
        {
            StateStore.GlobalSlot slot = State.Globals[name];
            BeforeHostEdit();
            // A replayed edit may carry a value from an older program: migrate it to the current type.
            if (value is not null && !slot.Type.IsInstanceOfType(value) && ValueMigrator.TryConvert(value, slot.Type, out object? migrated)) value = migrated;
            object? old = slot.Cell.Committed;
            slot.Cell.Committed = value;
            Touched(name, null, old, value);
            RecordEdit(new SetGlobalEdit(name, value));
            if (_replaying == 0) Changes.Add(name, new Change(FrameCount, null, value, "host"));
            AfterHostEdit([name]);
        }
    }

    public void SetGlobalJson(string name, string json)
    {
        lock (Sync) SetGlobal(name, StateJson.Deserialize(json, State.Globals[name].Type));
    }

    /// <summary>The program's [Input] and [Output] variables, by name.</summary>
    public IReadOnlyList<string> Inputs => Analysis.Variables.Values.Where(v => v.World == WorldRole.Input && v.Kind != VariableKind.Builtin).Select(v => v.Name).Order(StringComparer.Ordinal).ToList();

    public IReadOnlyList<string> Outputs => Analysis.Variables.Values.Where(v => v.World == WorldRole.Output && v.Kind != VariableKind.Builtin).Select(v => v.Name).Order(StringComparer.Ordinal).ToList();

    /// <summary>
    /// What a host calls to give the program an [Input]: best from inside the input callback of <see cref="Advance"/>, which runs
    /// only when a frame does. The write is recorded with the frame (a host edit), so replays see it; a value equal
    /// to the current one is not a write. A value of a host-side type of the same shape is converted to the program's type.
    /// </summary>
    public void SetInput(string name, object? value)
    {
        lock (Sync)
        {
            if (!State.Globals.TryGetValue(name, out StateStore.GlobalSlot? slot)) throw new KeyNotFoundException($"No global '{name}'.");
            if (!Analysis.Variables.TryGetValue(name, out VariableDecl? v) || v.World != WorldRole.Input) throw new InvalidOperationException($"'{name}' is not an [Input] of the program.");
            if (value is not null && !slot.Type.IsInstanceOfType(value)) value = ValueMigrator.TryConvert(value, slot.Type, out object? converted, byShape: true) ? converted : throw new InvalidCastException($"Cannot convert {value.GetType().Name} to the type of '{name}'.");
            if (Equals(slot.Cell.Committed, value)) return;
            SetGlobal(name, value);
        }
    }

    /// <summary><see cref="SetInput"/> from JSON (property names as the program's type has them).</summary>
    public void SetInputJson(string name, string json)
    {
        lock (Sync)
        {
            if (!State.Globals.TryGetValue(name, out StateStore.GlobalSlot? slot)) throw new KeyNotFoundException($"No global '{name}'.");
            SetInput(name, StateJson.Deserialize(json, slot.Type));
        }
    }

    /// <summary>An output (or any variable) converted to a host-side type of the same shape (records by property name).</summary>
    public T? GetAs<T>(string name)
    {
        object? value = GetGlobal(name);
        return value is T t ? t : value is not null && ValueMigrator.TryConvert(value, typeof(T), out object? converted, byShape: true) ? (T?)converted : default;
    }

    /// <summary>Live entities that have the given component, in id order.</summary>
    public IReadOnlyList<Entity> EntitiesWith(string component)
    {
        lock (Sync) return State.Tables[component].Table.LiveIds.Select(id => new Entity(id)).ToList();
    }

    public object? GetComponent(string component, Entity e)
    {
        lock (Sync) return State.Tables[component].Table.TryGet(e, out object? v) ? v : null;
    }

    public T GetComponent<T>(string component, Entity e) => (T)GetComponent(component, e)!;

    public void SetComponent(string component, Entity e, object? value)
    {
        lock (Sync)
        {
            if (!Entities.IsLive(e.Id)) throw new InvalidOperationException($"Entity {e} is not live.");
            ComponentTable table = State.Tables[component].Table;
            BeforeHostEdit();
            if (value is not null && !table.ValueType.IsInstanceOfType(value) && ValueMigrator.TryConvert(value, table.ValueType, out object? migrated)) value = migrated;
            object? old = table.Live.TryGetValue(e.Id, out object? before) ? before : null;
            table.SetLiveDirect(e.Id, value);
            Touched(component, e.Id, old, value);
            RecordEdit(new SetComponentEdit(component, e.Id, value));
            if (_replaying == 0) Changes.Add(component, new Change(FrameCount, e.Id, value, "host"));
            AfterHostEdit([component]);
        }
    }

    public void SetComponentJson(string component, Entity e, string json)
    {
        lock (Sync) SetComponent(component, e, StateJson.Deserialize(json, State.Tables[component].Table.ValueType));
    }

    /// <summary>Spawns a live entity immediately with the given components (component name → JSON value).</summary>
    public Entity SpawnNow(IReadOnlyDictionary<string, string> componentsJson)
    {
        lock (Sync)
        {
            BeforeHostEdit();
            _editDepth++;
            Entity e;
            try
            {
                e = Entities.SpawnLiveNow();
                foreach ((string? name, string? json) in componentsJson) SetComponentJson(name, e, json);
            }
            finally
            {
                _editDepth--;
            }
            RecordEdit(new SpawnEdit(new Dictionary<string, string>(componentsJson), e.Id));
            AfterHostEdit([.. componentsJson.Keys, BuiltinNames.Entities]);
            return e;
        }
    }

    /// <summary>Destroys an entity immediately, removing it from every table.</summary>
    public void DestroyNow(Entity e)
    {
        lock (Sync)
        {
            BeforeHostEdit();
            foreach ((string? name, StateStore.TableSlot? slot) in State.Tables)
                slot.Table.Purge(e.Id);
            Entities.DestroyNow(e.Id);
            RecordEdit(new DestroyEdit(e.Id));
            AfterHostEdit(null);
        }
    }

    /// <summary>
    /// A host write counts as written and changed in the next instant (TRIGGERS_SPEC 3.2), like a spawned entity's values.
    /// If the variable already has such a delivery pending, it keeps its original old value.
    /// </summary>
    private void Touched(string name, int? entity, object? old, object? value)
    {
        int existing = _pending.FindIndex(p => p.OnlyFunction is null && p.Writer == Host && p.Variable == name && p.Entity == entity);
        if (existing >= 0)
        {
            _pending[existing] = _pending[existing] with { New = value };
            return;
        }
        _pending.Add(new PendingTrigger(name, entity, old, value, Host, Write: true, Change: true));
    }

    /// <summary>
    /// A small live summary of a variable for the editor: a global's value, a component's live entity count, the number of
    /// entities for the built-in <c>Entities</c>, the number of draw commands for <c>Screen</c>, and an input's value.
    /// </summary>
    public System.Text.Json.Nodes.JsonNode? AggregateJson(string name)
    {
        lock (Sync)
        {
            if (State.Globals.TryGetValue(name, out StateStore.GlobalSlot? g)) return StateJson.ToNode(g.Cell.Committed);
            if (State.Tables.TryGetValue(name, out StateStore.TableSlot? t)) return t.Table.LiveCount;
            if (name == BuiltinNames.Screen) return ((DrawList)Screen.Committed!).Count;
            return VariableJson(name);
        }
    }

    /// <summary>What <see cref="AggregateJson"/> summarises, as it is: a global's or an input's value, or a count. Safe to read outside the lock (values are immutable).</summary>
    public object? AggregateValue(string name)
    {
        lock (Sync)
        {
            if (State.Globals.TryGetValue(name, out StateStore.GlobalSlot? g)) return g.Cell.Committed;
            if (State.Tables.TryGetValue(name, out StateStore.TableSlot? t)) return t.Table.LiveCount;
            if (name == BuiltinNames.Screen) return ((DrawList)Screen.Committed!).Count;
            return name == BuiltinNames.Entities ? Entities.Live.Count : InputValue(name);
        }
    }

    /// <summary>A JSON snapshot of one variable: a global's value, a component table (entity id → value), or a built-in.</summary>
    public System.Text.Json.Nodes.JsonNode? VariableJson(string name)
    {
        lock (Sync)
        {
            if (State.Globals.TryGetValue(name, out StateStore.GlobalSlot? g)) return StateJson.ToNode(g.Cell.Committed);
            if (State.Tables.TryGetValue(name, out StateStore.TableSlot? t))
            {
                JsonObject obj = new System.Text.Json.Nodes.JsonObject();
                foreach ((int id, object? value) in t.Table.SnapshotLive()) obj[id.ToString()] = StateJson.ToNode(value);
                return obj;
            }
            if (name == BuiltinNames.Screen) return StateJson.ToNode(Screen.Committed);
            if (name == BuiltinNames.Entities) return Entities.Live.Count;
            return InputValue(name) is { } input ? StateJson.ToNode(input) : null;
        }
    }
}
