using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Ripple.Builtins;

namespace Ripple.Runtime;

/// <summary>JSON conversion of program values and whole-state dumps.</summary>
public static class StateJson
{
    public static readonly JsonSerializerOptions Options = CreateOptions(indented: false);
    public static readonly JsonSerializerOptions IndentedOptions = CreateOptions(indented: true);

    private static JsonSerializerOptions CreateOptions(bool indented) => new()
    {
        IncludeFields = true,
        WriteIndented = indented,
        PropertyNameCaseInsensitive = true,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals,
        Converters = { new JsonStringEnumConverter(), new EntityConverter(), new InputStateConverter() },
    };

    public static string Serialize(object? value) => JsonSerializer.Serialize(value, value?.GetType() ?? typeof(object), Options);

    public static JsonNode? ToNode(object? value) => JsonSerializer.SerializeToNode(value, value?.GetType() ?? typeof(object), Options);

    public static object? Deserialize(string json, Type type) => JsonSerializer.Deserialize(json, type, Options);

    /// <summary>
    /// The complete program state as JSON: frame, time, entities, every global and every component
    /// table (entity id → value). Two runs with the same seed and input produce identical dumps.
    /// </summary>
    public static string Dump(RippleRuntime runtime)
    {
        lock (runtime.Sync)
        {
            JsonObject globals = new JsonObject();
            foreach ((string? name, StateStore.GlobalSlot? slot) in runtime.State.Globals.OrderBy(g => g.Key, StringComparer.Ordinal))
                globals[name] = ToNode(slot.Cell.Committed);

            JsonObject components = new JsonObject();
            foreach ((string? name, StateStore.TableSlot? slot) in runtime.State.Tables.OrderBy(t => t.Key, StringComparer.Ordinal))
            {
                JsonObject table = new JsonObject();
                foreach ((int id, object? value) in slot.Table.SnapshotLive())
                    table[id.ToString()] = ToNode(value);
                components[name] = table;
            }

            JsonObject root = new JsonObject
            {
                ["frame"] = runtime.FrameCount,
                ["runSeed"] = runtime.RunSeed,
                ["time"] = runtime.Time,
                ["nextEntityId"] = runtime.Entities.NextId,
                ["entities"] = new JsonArray(runtime.Entities.Live.Select(id => (JsonNode)id).ToArray()),
                ["globals"] = globals,
                ["components"] = components,
            };
            return root.ToJsonString(IndentedOptions);
        }
    }

    private sealed class EntityConverter : JsonConverter<Entity>
    {
        public override Entity Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            reader.TokenType == JsonTokenType.StartObject
                ? new Entity(JsonSerializer.Deserialize<JsonElement>(ref reader).GetProperty("Id").GetInt32())
                : new Entity(reader.GetInt32());

        public override void Write(Utf8JsonWriter writer, Entity value, JsonSerializerOptions options) => writer.WriteNumberValue(value.Id);
    }

    private sealed class InputStateConverter : JsonConverter<InputState>
    {
        public override InputState Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            JsonElement element = JsonSerializer.Deserialize<JsonElement>(ref reader);
            IEnumerable<Key> Keys(string name) => element.TryGetProperty(name, out JsonElement p)
                ? p.EnumerateArray().Select(k => Enum.Parse<Key>(k.GetString()!)) : [];
            return new InputState([.. Keys("down")], [.. Keys("pressed")], [.. Keys("released")]);
        }

        public override void Write(Utf8JsonWriter writer, InputState value, JsonSerializerOptions options)
        {
            writer.WriteStartObject();
            foreach ((string? name, System.Collections.Immutable.ImmutableHashSet<Key>? set) in new[] { ("down", value.DownKeys), ("pressed", value.PressedKeys), ("released", value.ReleasedKeys) })
            {
                writer.WriteStartArray(name);
                foreach (Key k in set.OrderBy(k => k)) writer.WriteStringValue(k.ToString());
                writer.WriteEndArray();
            }
            writer.WriteEndObject();
        }
    }
}
