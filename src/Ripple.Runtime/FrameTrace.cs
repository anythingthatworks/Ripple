using System.Text.Json.Serialization;

namespace Ripple.Runtime;

/// <summary>What a function did in one instant, over all its invocations.</summary>
/// <param name="Order">Position in the schedule (0-based, as in the analyzer's order).</param>
/// <param name="Entities">Entities processed, for per-entity functions.</param>
/// <param name="Changed">Variables it wrote, with how many writes (happenings).</param>
/// <param name="Invocations">How many times it ran.</param>
public sealed record ListenerRun(string Name, int Order, double DurationMs, int? Entities, IReadOnlyDictionary<string, long> Changed, int Invocations = 1);

/// <summary>Work done at the end of an instant: buffered spawns and destroys.</summary>
public sealed record EndOfFrameTrace(int Spawned, int Destroyed, double DurationMs);

/// <summary>
/// One write (TRIGGERS_SPEC 6): who wrote which variable (and entity), the value it replaced in the writer's view, and the
/// value written. Writers that are not functions: "$world" (inputs), "$init" (first instant and new globals), "$spawn"
/// (a spawned entity's components), "$host" (an edit from outside).
/// </summary>
public sealed record Happening(int Index, string Writer, string Variable, int? Entity,
    [property: JsonIgnore] object? Old, [property: JsonIgnore] object? New, int? Invocation = null);

/// <summary>One run of a function and what triggered it.</summary>
/// <param name="Trigger">"set", "change", "deferred set", "deferred change".</param>
/// <param name="Happening">For on-set runs, the index of the happening that caused it.</param>
public sealed record InvocationTrace(int Index, string Function, int Order, string Trigger, IReadOnlyList<string> Variables, int? Entity, int? Happening, int Depth);

/// <summary>One function's part in a variable's settled value.</summary>
/// <param name="Kind">"set" or "add".</param>
/// <param name="Value">For a set, the value set; for an add, the writer's value after adding.</param>
public sealed record Contribution(string Function, int Invocation, string Kind, [property: JsonIgnore] object? Value);

/// <summary>A variable (or one entity's entry) that was written this instant: its start value, settled value and the contributions.</summary>
/// <param name="Conflict">More than one function set it, and something cares about its settled value.</param>
public sealed record SettledValue(string Variable, int? Entity, [property: JsonIgnore] object? Start, [property: JsonIgnore] object? Settled,
    IReadOnlyList<Contribution> Contributions, bool Changed, bool Conflict);

/// <summary>
/// What an instant delivers before anything runs: the first write of a spawned entity's components, a host edit, a new
/// global after a reload (each written and changed), or a deferred trigger from the previous instant (5.3), which only
/// <see cref="OnlyFunction"/> receives.
/// </summary>
public sealed record PendingTrigger(string Variable, int? Entity, object? Old, object? New, string Writer, bool Write, bool Change, string? OnlyFunction = null);

/// <summary>What happened in one instant, in schedule order (TRIGGERS_SPEC 7.5).</summary>
public sealed record FrameTrace(
    long Frame,
    double DurationMs,
    IReadOnlyList<ListenerRun> Listeners,
    double SinkDurationMs,
    EndOfFrameTrace EndOfFrame,
    IReadOnlyList<string> ChangedVariables)
{
    /// <summary>Every write, in order, including the world's input writes.</summary>
    [JsonIgnore] public IReadOnlyList<Happening> Happenings { get; init; } = [];

    /// <summary>Every invocation and what triggered it.</summary>
    [JsonIgnore] public IReadOnlyList<InvocationTrace> Invocations { get; init; } = [];

    /// <summary>Every written variable's settled value with its contributions.</summary>
    [JsonIgnore] public IReadOnlyList<SettledValue> Settled { get; init; } = [];

    /// <summary>Variables (or entries, "Name[id]") that more than one function set.</summary>
    public IReadOnlyList<string> Conflicts { get; init; } = [];

    /// <summary>Triggers delivered at the start of this instant (spawns, host edits, new globals, deferred edges).</summary>
    [JsonIgnore] public IReadOnlyList<PendingTrigger> Delivered { get; init; } = [];

    /// <summary>Definitions recomputed in this instant, in schedule order (REACTIONS_SPEC 9.3).</summary>
    public IReadOnlyList<string> Definitions { get; init; } = [];
}

public sealed record FrameSummary(long Frame, double DurationMs);

/// <summary>How many recent instants the runtime keeps: 10 seconds at 60 fps (HISTORY_SPEC H2).</summary>
public static class TraceBuffer
{
    public const int DefaultCapacity = 600;
}
