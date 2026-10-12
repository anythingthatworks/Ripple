using System.Text.Json.Nodes;
using Ripple.Core;
using Ripple.Language;
using Ripple.Runtime;

namespace Ripple.Editor;

/// <summary>The language service's view of a running <see cref="ProgramHost"/>.</summary>
public sealed class HostLanguageContext(ProgramHost host) : IProgramContext
{
    public ProgramAnalysis Analysis => host.LatestAnalysis;
    public int Version => host.Version;
    public ILiveInfo? Live { get; } = new RuntimeLiveInfo(host.Runtime);
}

/// <summary>Live numbers for hovers, taken from the runtime when a request is served. Rates are over the last two seconds of frames.</summary>
public sealed class RuntimeLiveInfo(RippleRuntime runtime) : ILiveInfo
{
    private const int WindowFrames = 120;
    private const double FramesPerSecond = 60;

    public bool Paused => runtime.Paused;
    public long Frame => Math.Max(0, runtime.FrameCount - 1);

    public string? ValueJson(string variable) => runtime.VariableJson(variable)?.ToJsonString();

    public string? PreviousValueJson(string variable) => runtime.PreviousVariableJson(variable)?.ToJsonString();

    public int? EntityCount(string component) =>
        runtime.AggregateJson(component) is JsonValue v && v.TryGetValue<int>(out var count) ? count : null;

    public double? ChangesPerSecond(string variable) =>
        Recent() is { Count: > 0 } frames ? frames.Count(f => f.ChangedVariables.Contains(variable)) / Seconds(frames) : null;

    public double? EmitsPerSecond(string evt) =>
        Recent() is { Count: > 0 } frames ? frames.Sum(f => f.EndOfFrame.EventsEmitted.GetValueOrDefault(evt)) / Seconds(frames) : null;

    public ListenerStats? Listener(string name)
    {
        var frames = Recent();
        if (frames.Count == 0) return null;
        var runs = frames.SelectMany(f => f.Listeners.Where(r => r.Name == name)).ToList();
        var last = frames[^1].Listeners.FirstOrDefault(r => r.Name == name);
        return new ListenerStats(runs.Count / Seconds(frames), runs.Count == 0 ? 0 : runs.Average(r => r.DurationMs), last?.Entities);
    }

    private List<FrameTrace> Recent()
    {
        var traces = runtime.Traces;
        return traces.Skip(Math.Max(0, traces.Count - WindowFrames)).ToList();
    }

    private static double Seconds(List<FrameTrace> frames) => frames.Count / FramesPerSecond;
}
