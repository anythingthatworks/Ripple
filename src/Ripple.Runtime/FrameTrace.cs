using System.Text.Json.Serialization;

namespace Ripple.Runtime;

/// <summary>One listener run within a frame.</summary>
/// <param name="Order">Position in the program's execution order (0-based, as in the analyzer's order).</param>
/// <param name="Entities">Entities processed, for per-entity listeners.</param>
/// <param name="Changed">Variables this run actually changed, with how many times (entity values, emits, or 1 for a global).</param>
public sealed record ListenerRun(string Name, int Order, double DurationMs, int? Entities, IReadOnlyDictionary<string, long> Changed);

/// <summary>Work done at the end of a frame: buffered structural changes and the events that were cleared.</summary>
public sealed record EndOfFrameTrace(int Spawned, int Destroyed, IReadOnlyDictionary<string, int> EventsEmitted, double DurationMs)
{
    /// <summary>
    /// References to the event payloads emitted this frame, up to <see cref="RippleRuntime.MaxPayloadsPerEvent"/> per event
    /// (<see cref="EventsEmitted"/> has the full counts). Payloads are immutable, so keeping them is cheap.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, IReadOnlyList<object?>>? Payloads { get; init; }
}

/// <summary>
/// What happened in one frame, in execution order. Values are deliberately not stored, only names, counts, durations
/// and event payloads, so tracing stays cheap enough to leave on while the editor is attached.
/// </summary>
public sealed record FrameTrace(
    long Frame,
    double DurationMs,
    IReadOnlyList<ListenerRun> Listeners,
    double SinkDurationMs,
    EndOfFrameTrace EndOfFrame,
    IReadOnlyList<string> ChangedVariables);

public sealed record FrameSummary(long Frame, double DurationMs);

/// <summary>How many recent frames the runtime keeps: 10 seconds at 60 fps (HISTORY_SPEC H2).</summary>
public static class TraceBuffer
{
    public const int DefaultCapacity = 600;
}
