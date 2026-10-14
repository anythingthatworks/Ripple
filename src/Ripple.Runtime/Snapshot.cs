using System.Collections.Immutable;
using Ripple.Builtins;

namespace Ripple.Runtime;

/// <summary>
/// The whole program state at an instant boundary (HISTORY_SPEC H2): references to global values and to each table's
/// immutable live map, the world's inputs, and the triggers waiting for the next instant.
/// </summary>
public sealed class StateSnapshot
{
    public sealed record GlobalValue(string Name, object? Value, Type Type, string TypeName);

    public sealed record TableValue(string Name, ImmutableSortedDictionary<int, object?> Live, long Version, Type ValueType, string TypeName);

    public required IReadOnlyList<GlobalValue> Globals { get; init; }
    public required IReadOnlyList<TableValue> Tables { get; init; }
    public required EntitySnapshot Entities { get; init; }

    // ---- the world's inputs, as last written
    public required float Time { get; init; }
    public required long FrameCount { get; init; }

    /// <summary>The previous instant's keys: the key variables' values, and what pressed and released are relative to.</summary>
    public required InputState Keys { get; init; }
    public required int ScreenWidth { get; init; }
    public required int ScreenHeight { get; init; }
    public required bool Started { get; init; }

    /// <summary>What the window showed: the settled <c>Screen</c> of the instant that ended here.</summary>
    public required DrawList Screen { get; init; }

    /// <summary>What the next instant delivers before anything runs: spawns, host edits, new globals, deferred triggers.</summary>
    public required IReadOnlyList<PendingTrigger> Pending { get; init; }

    /// <summary>Which compiled program the values belong to; restoring under another one re-binds (a hot reload into the past).</summary>
    public required int ProgramGeneration { get; init; }

    public object? Global(string name) => Globals.FirstOrDefault(g => g.Name == name)?.Value;

    public TableValue? Table(string name) => Tables.FirstOrDefault(t => t.Name == name);

    public bool HasGlobal(string name) => Globals.Any(g => g.Name == name);
}
