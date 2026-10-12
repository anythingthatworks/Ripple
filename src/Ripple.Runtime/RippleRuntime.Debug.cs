using Ripple.Builtins;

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
        lock (Sync) return State.Globals.TryGetValue(name, out var slot) ? slot.Box.Value : throw new KeyNotFoundException($"No global '{name}'.");
    }

    public T GetGlobal<T>(string name) => (T)GetGlobal(name)!;

    public void SetGlobal(string name, object? value)
    {
        lock (Sync)
        {
            var slot = State.Globals[name];
            BeforeHostEdit();
            // A replayed edit may carry a value from an older program: migrate it to the current type.
            if (value is not null && !slot.Type.IsInstanceOfType(value) && ValueMigrator.TryConvert(value, slot.Type, out var migrated)) value = migrated;
            slot.Box.Value = value;
            Touched(name);
            RecordEdit(new SetGlobalEdit(name, value));
        }
    }

    public void SetGlobalJson(string name, string json)
    {
        lock (Sync) SetGlobal(name, StateJson.Deserialize(json, State.Globals[name].Type));
    }

    /// <summary>Live entities that have the given component, in id order.</summary>
    public IReadOnlyList<Entity> EntitiesWith(string component)
    {
        lock (Sync) return State.Tables[component].Table.LiveIds.Select(id => new Entity(id)).ToList();
    }

    public object? GetComponent(string component, Entity e)
    {
        lock (Sync) return State.Tables[component].Table.TryGet(e, out var v) ? v : null;
    }

    public T GetComponent<T>(string component, Entity e) => (T)GetComponent(component, e)!;

    public void SetComponent(string component, Entity e, object? value)
    {
        lock (Sync)
        {
            if (!Entities.IsLive(e.Id)) throw new InvalidOperationException($"Entity {e} is not live.");
            var table = State.Tables[component].Table;
            BeforeHostEdit();
            if (value is not null && !table.ValueType.IsInstanceOfType(value) && ValueMigrator.TryConvert(value, table.ValueType, out var migrated)) value = migrated;
            table.SetLiveDirect(e.Id, value);
            Touched(component);
            RecordEdit(new SetComponentEdit(component, e.Id, value));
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
                foreach (var (name, json) in componentsJson) SetComponentJson(name, e, json);
                _carryOver.Add(Builtins.BuiltinNames.Entities);
            }
            finally
            {
                _editDepth--;
            }
            RecordEdit(new SpawnEdit(new Dictionary<string, string>(componentsJson), e.Id));
            return e;
        }
    }

    /// <summary>Destroys an entity immediately, removing it from every table.</summary>
    public void DestroyNow(Entity e)
    {
        lock (Sync)
        {
            BeforeHostEdit();
            foreach (var (name, slot) in State.Tables)
                if (slot.Table.Purge(e.Id)) Touched(name);
            Entities.DestroyNow(e.Id);
            _carryOver.Add(Builtins.BuiltinNames.Entities);
            RecordEdit(new DestroyEdit(e.Id));
        }
    }

    /// <summary>
    /// Marks a variable changed by the host between frames. The edit counts as part of the state at the end
    /// of the last frame, so its Previous snapshot (if any) is refreshed too.
    /// </summary>
    private void Touched(string name)
    {
        _carryOver.Add(name);
        if (_previousVariables.Contains(name)) State.SnapshotPrevious([name]);
    }

    /// <summary>
    /// A small live summary of a variable for the editor: a global's value, a component's live entity count,
    /// the number of entities for the built-in <c>Entities</c>, the held keys for <c>Keys</c>, and the value of other
    /// built-ins. Events return null (their rate comes from frame traces).
    /// </summary>
    public System.Text.Json.Nodes.JsonNode? AggregateJson(string name)
    {
        lock (Sync)
        {
            if (State.Globals.TryGetValue(name, out var g)) return StateJson.ToNode(g.Box.Value);
            if (State.Tables.TryGetValue(name, out var t)) return t.Table.LiveCount;
            if (State.EventQueues.ContainsKey(name)) return null;
            return name switch
            {
                "Keys" => new System.Text.Json.Nodes.JsonArray(Keys.DownKeys.Order().Select(k => (System.Text.Json.Nodes.JsonNode)k.ToString()).ToArray()),
                _ => VariableJson(name),
            };
        }
    }

    /// <summary>
    /// A variable's value at the end of the previous frame, for the editor's <c>Previous(X)</c> hover: a global's value,
    /// or a component table (entity id → value). Null for events and for variables nothing reads through Previous.
    /// </summary>
    public System.Text.Json.Nodes.JsonNode? PreviousVariableJson(string name)
    {
        lock (Sync)
        {
            if (State.Globals.ContainsKey(name)) return StateJson.ToNode(State.PreviousGlobal(name));
            if (State.Tables.ContainsKey(name))
            {
                var obj = new System.Text.Json.Nodes.JsonObject();
                foreach (var (id, value) in State.PreviousTable(name).SnapshotLive()) obj[id.ToString()] = StateJson.ToNode(value);
                return obj;
            }
            return null;
        }
    }

    /// <summary>A JSON snapshot of one variable: a global's value or a component table (entity id → value).</summary>
    public System.Text.Json.Nodes.JsonNode? VariableJson(string name)
    {
        lock (Sync)
        {
            if (State.Globals.TryGetValue(name, out var g)) return StateJson.ToNode(g.Box.Value);
            if (State.Tables.TryGetValue(name, out var t))
            {
                var obj = new System.Text.Json.Nodes.JsonObject();
                foreach (var (id, value) in t.Table.SnapshotLive()) obj[id.ToString()] = StateJson.ToNode(value);
                return obj;
            }
            if (State.EventQueues.TryGetValue(name, out var e)) return new System.Text.Json.Nodes.JsonArray(e.Queue.Items.Select(StateJson.ToNode).ToArray());
            return name switch
            {
                "Time" => Time,
                "DeltaTime" => DeltaTime,
                "FrameCount" => FrameCount,
                "ScreenWidth" => ScreenWidth,
                "ScreenHeight" => ScreenHeight,
                "Keys" => StateJson.ToNode(Keys),
                "Entities" => Entities.Live.Count,
                "RunSeed" => RunSeed,
                _ => null,
            };
        }
    }
}
