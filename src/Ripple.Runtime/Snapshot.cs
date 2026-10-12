using System.Collections.Immutable;
using Ripple.Builtins;

namespace Ripple.Runtime;

/// <summary>
/// The whole program state at a frame boundary (HISTORY_SPEC H2). Values are immutable (RP008), so the snapshot is
/// shallow: references to global values, to each table's immutable live map, and to the previous-frame snapshots.
/// Events are always empty at a frame boundary, so only their names and types are kept.
/// </summary>
public sealed class StateSnapshot
{
    public sealed record GlobalValue(string Name, object? Value, Type Type, string TypeName);

    public sealed record TableValue(string Name, ImmutableSortedDictionary<int, object?> Live, long Version, Type ValueType, string TypeName);

    public sealed record EventShape(string Name, Type ValueType, string TypeName);

    public required IReadOnlyList<GlobalValue> Globals { get; init; }
    public required IReadOnlyList<TableValue> Tables { get; init; }
    public required IReadOnlyList<EventShape> Events { get; init; }
    public required IReadOnlyDictionary<string, object?> PreviousGlobals { get; init; }
    public required IReadOnlyDictionary<string, ImmutableSortedDictionary<int, object?>> PreviousTables { get; init; }
    public required IReadOnlyDictionary<string, object?[]> PreviousEvents { get; init; }
    public required EntitySnapshot Entities { get; init; }

    // ---- runtime fields
    public required float Time { get; init; }
    public required long FrameCount { get; init; }

    /// <summary>The previous frame's input, needed to tell pressed and released keys from held ones.</summary>
    public required InputState Keys { get; init; }
    public required int ScreenWidth { get; init; }
    public required int ScreenHeight { get; init; }

    // ---- scheduler bookkeeping
    public required IReadOnlyCollection<string> CarryOver { get; init; }
    public required IReadOnlyCollection<string> ChangedLastFrame { get; init; }
    public required bool RunAllGlobals { get; init; }

    /// <summary>Which compiled program the values belong to; restoring under another one re-binds (a hot reload into the past).</summary>
    public required int ProgramGeneration { get; init; }

    public object? Global(string name) => Globals.FirstOrDefault(g => g.Name == name)?.Value;

    public TableValue? Table(string name) => Tables.FirstOrDefault(t => t.Name == name);

    public bool HasGlobal(string name) => Globals.Any(g => g.Name == name);
}
