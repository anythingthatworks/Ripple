using System.Buffers;
using System.Collections.Immutable;
using System.IO.Hashing;
using System.Text;
using System.Text.Json;
using Ripple.Builtins;

namespace Ripple.Runtime;

/// <summary>
/// Per-variable hashes of the state at the end of a frame, plus their combination (HISTORY_SPEC H2). Built-ins other than
/// <c>Entities</c> are left out: they come from the tape (Keys) or the frame number (Time, FrameCount).
/// </summary>
public sealed record FrameHash(ImmutableSortedDictionary<string, ulong> Variables, ulong Combined)
{
    /// <summary>Variables present on both sides whose hashes differ, in name order.</summary>
    public IReadOnlyList<string> DifferencesFrom(FrameHash other) =>
        Variables.Where(v => other.Variables.TryGetValue(v.Key, out var h) && h != v.Value).Select(v => v.Key).ToList();

    /// <summary>Variables present on only one side, in name order.</summary>
    public IReadOnlyList<string> OnlyOneSide(FrameHash other) =>
        Variables.Keys.Except(other.Variables.Keys).Concat(other.Variables.Keys.Except(Variables.Keys)).Order(StringComparer.Ordinal).ToList();
}

/// <summary>
/// Hashes values by serializing them through <see cref="StateJson"/> into a 64-bit XxHash. One instance per runtime; it
/// reuses its buffers, so hashing allocates little. Not thread-safe (the runtime calls it under its lock).
/// </summary>
internal sealed class StateHasher
{
    public const string EntitiesName = BuiltinNames.Entities;

    private readonly ArrayBufferWriter<byte> _buffer = new(4096);
    private readonly Utf8JsonWriter _writer;

    public StateHasher() => _writer = new Utf8JsonWriter(_buffer, new JsonWriterOptions { SkipValidation = true });

    private ulong Finish()
    {
        _writer.Flush();
        var hash = XxHash64.HashToUInt64(_buffer.WrittenSpan);
        _buffer.ResetWrittenCount();
        _writer.Reset(_buffer);
        return hash;
    }

    public ulong Value(object? value, Type type)
    {
        JsonSerializer.Serialize(_writer, value, value?.GetType() ?? type, StateJson.Options);
        return Finish();
    }

    public ulong Table(ImmutableSortedDictionary<int, object?> live, Type valueType)
    {
        _writer.WriteStartArray();
        foreach (var (id, value) in live)
        {
            _writer.WriteNumberValue(id);
            JsonSerializer.Serialize(_writer, value, value?.GetType() ?? valueType, StateJson.Options);
        }
        _writer.WriteEndArray();
        return Finish();
    }

    public ulong Events(IReadOnlyList<object?> items, Type valueType)
    {
        _writer.WriteStartArray();
        foreach (var item in items) JsonSerializer.Serialize(_writer, item, item?.GetType() ?? valueType, StateJson.Options);
        _writer.WriteEndArray();
        return Finish();
    }

    public ulong Entities(EntityStore entities)
    {
        _writer.WriteStartArray();
        _writer.WriteNumberValue(entities.NextId);
        foreach (var id in entities.Live) _writer.WriteNumberValue(id);
        _writer.WriteEndArray();
        return Finish();
    }

    public static ulong Combine(ImmutableSortedDictionary<string, ulong> variables)
    {
        var hash = new XxHash64();
        Span<byte> bytes = stackalloc byte[8];
        foreach (var (name, value) in variables)
        {
            hash.Append(Encoding.UTF8.GetBytes(name));
            BitConverter.TryWriteBytes(bytes, value);
            hash.Append(bytes);
        }
        return hash.GetCurrentHashAsUInt64();
    }

    /// <summary>
    /// The hash of the state at the end of a frame. Variables in <paramref name="changed"/> are hashed again; the rest keep
    /// their hash from <paramref name="previous"/>. Events are hashed from the payloads emitted this frame (they are cleared
    /// at the end of every frame). Without a previous hash every variable is hashed.
    /// </summary>
    public FrameHash Hash(StateStore state, IReadOnlySet<string> changed, FrameHash? previous)
    {
        var builder = previous is null ? ImmutableSortedDictionary.CreateBuilder<string, ulong>(StringComparer.Ordinal) : previous.Variables.ToBuilder();
        foreach (var (name, slot) in state.Globals)
            if (previous is null || changed.Contains(name) || !builder.ContainsKey(name)) builder[name] = Value(slot.Box.Value, slot.Type);
        foreach (var (name, slot) in state.Tables)
            if (previous is null || changed.Contains(name) || !builder.ContainsKey(name)) builder[name] = Table(slot.Table.Live, slot.Table.ValueType);
        foreach (var (name, slot) in state.EventQueues)
            builder[name] = slot.Queue.Count == 0 ? EmptyEvents : Events(slot.Queue.Items, slot.Queue.ValueType);
        if (previous is null || changed.Contains(EntitiesName) || !builder.ContainsKey(EntitiesName)) builder[EntitiesName] = Entities(state.Entities);
        if (previous is not null)
            foreach (var name in builder.Keys.Where(n => n != EntitiesName && !state.Globals.ContainsKey(n) && !state.Tables.ContainsKey(n) && !state.EventQueues.ContainsKey(n)).ToList())
                builder.Remove(name);
        var variables = builder.ToImmutable();
        return new FrameHash(variables, Combine(variables));
    }

    private static readonly ulong EmptyEvents = XxHash64.HashToUInt64("[]"u8);
}
