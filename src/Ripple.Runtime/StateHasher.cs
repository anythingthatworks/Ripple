using System.Buffers;
using System.Collections.Immutable;
using System.IO.Hashing;
using System.Text;
using System.Text.Json;
using Ripple.Builtins;

namespace Ripple.Runtime;

/// <summary>
/// Per-variable hashes of the state at the end of a frame, plus their combination (HISTORY_SPEC H2). Built-ins other than
/// <c>Entities</c> are left out: they come from the tape (Keys) or the frame number (Time, FrameCount). Nothing is hashed
/// until it is asked for: live frames, whose hashes are only needed when they are replayed, cost a few references. Frames
/// share the part of a variable that did not change between them, so it is hashed once, and comparing two frames only hashes what
/// may differ.
/// </summary>
public sealed class FrameHash
{
    private readonly ImmutableSortedDictionary<string, HashPart> _parts;
    private readonly Lazy<ImmutableSortedDictionary<string, ulong>> _variables;
    private readonly Lazy<ulong> _combined;

    internal FrameHash(ImmutableSortedDictionary<string, HashPart> parts)
    {
        _parts = parts;
        _variables = new(() => _parts.ToImmutableSortedDictionary(p => p.Key, p => p.Value.Hash, StringComparer.Ordinal));
        _combined = new(() => StateHasher.Combine(Variables));
    }

    internal ImmutableSortedDictionary<string, HashPart> Parts => _parts;

    public ImmutableSortedDictionary<string, ulong> Variables => _variables.Value;

    public ulong Combined => _combined.Value;

    /// <summary>Variables present on both sides whose hashes differ, in name order.</summary>
    public IReadOnlyList<string> DifferencesFrom(FrameHash other) =>
        _parts.Where(v => other._parts.TryGetValue(v.Key, out HashPart? o) && !ReferenceEquals(o, v.Value) && o.Hash != v.Value.Hash).Select(v => v.Key).ToList();

    /// <summary>Variables present on only one side, in name order.</summary>
    public IReadOnlyList<string> OnlyOneSide(FrameHash other) =>
        _parts.Keys.Except(other._parts.Keys).Concat(other._parts.Keys.Except(_parts.Keys)).Order(StringComparer.Ordinal).ToList();

    /// <summary>Whether both frames ended in the same state.</summary>
    public bool Same(FrameHash other) => _parts.Count == other._parts.Count && OnlyOneSide(other).Count == 0 && DifferencesFrom(other).Count == 0;
}

/// <summary>One variable's immutable value at the end of a frame, and its hash once someone has asked for it (the value is let go then).</summary>
internal sealed class HashPart(Action<Utf8JsonWriter> write)
{
    private Action<Utf8JsonWriter>? _write = write;
    private ulong _hash;

    public ulong Hash
    {
        get
        {
            lock (this)
            {
                if (_write is null) return _hash;
                ArrayBufferWriter<byte> buffer = new ArrayBufferWriter<byte>(4096);
                using (Utf8JsonWriter writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { SkipValidation = true })) _write(writer);
                _hash = XxHash64.HashToUInt64(buffer.WrittenSpan);
                _write = null;
                return _hash;
            }
        }
    }
}

/// <summary>Takes the hash of a frame's state: each value serialized through <see cref="StateJson"/> into a 64-bit XxHash, when needed.</summary>
internal sealed class StateHasher
{
    public const string EntitiesName = BuiltinNames.Entities;

    private static HashPart Value(object? value, Type type) =>
        new(w => JsonSerializer.Serialize(w, value, value?.GetType() ?? type, StateJson.Options));

    private static HashPart Table(ImmutableSortedDictionary<int, object?> live, Type valueType) => new(w =>
    {
        w.WriteStartArray();
        foreach ((int id, object? value) in live)
        {
            w.WriteNumberValue(id);
            JsonSerializer.Serialize(w, value, value?.GetType() ?? valueType, StateJson.Options);
        }
        w.WriteEndArray();
    });

    private static HashPart Entities(EntitySnapshot entities) => new(w =>
    {
        w.WriteStartArray();
        w.WriteNumberValue(entities.NextId);
        foreach (int id in entities.Live) w.WriteNumberValue(id);
        w.WriteEndArray();
    });

    public static ulong Combine(ImmutableSortedDictionary<string, ulong> variables)
    {
        XxHash64 hash = new XxHash64();
        Span<byte> bytes = stackalloc byte[8];
        foreach ((string? name, ulong value) in variables)
        {
            hash.Append(Encoding.UTF8.GetBytes(name));
            BitConverter.TryWriteBytes(bytes, value);
            hash.Append(bytes);
        }
        return hash.GetCurrentHashAsUInt64();
    }

    /// <summary>
    /// The hash of the state at the end of a frame. Variables in <paramref name="changed"/> are taken again; the rest keep
    /// theirs from <paramref name="previous"/>.
    /// Without a previous hash every variable is taken.
    /// </summary>
    public FrameHash Hash(StateStore state, IReadOnlySet<string> changed, FrameHash? previous)
    {
        ImmutableSortedDictionary<string, HashPart>.Builder builder = previous is null ? ImmutableSortedDictionary.CreateBuilder<string, HashPart>(StringComparer.Ordinal) : previous.Parts.ToBuilder();
        foreach ((string? name, StateStore.GlobalSlot? slot) in state.Globals)
            if (previous is null || changed.Contains(name) || !builder.ContainsKey(name)) builder[name] = Value(slot.Cell.Committed, slot.Type);
        foreach ((string? name, StateStore.TableSlot? slot) in state.Tables)
            if (previous is null || changed.Contains(name) || !builder.ContainsKey(name)) builder[name] = Table(slot.Table.Live, slot.Table.ValueType);
        if (previous is null || changed.Contains(EntitiesName) || !builder.ContainsKey(EntitiesName)) builder[EntitiesName] = Entities(state.Entities.Capture());
        if (previous is not null)
            foreach (string? name in builder.Keys.Where(n => n != EntitiesName && !state.Globals.ContainsKey(n) && !state.Tables.ContainsKey(n)).ToList())
                builder.Remove(name);
        return new FrameHash(builder.ToImmutable());
    }
}
