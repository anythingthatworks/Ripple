using Ripple.Builtins;

namespace Ripple.Runtime;

/// <summary>How the runtime advances (HISTORY_SPEC H3).</summary>
public enum PlaybackMode
{
    /// <summary>Keyboard input, at the time scale; the cursor is the head.</summary>
    Live,
    /// <summary>Advances only by step and seek.</summary>
    Paused,
    /// <summary>Input from the tape, at the time scale, from the cursor forward.</summary>
    Playback,
    /// <summary>As playback, from the loop's start to its end, repeating.</summary>
    Loop,
}

/// <summary>
/// One recorded frame: everything needed to compute it again, plus what happened (HISTORY_SPEC H2). Together with the run
/// seed, <see cref="Snapshot"/> + <see cref="HostEdits"/> + <see cref="Input"/> reproduce the frame exactly.
/// </summary>
public sealed class FrameRecord
{
    public FrameRecord(long frame, StateSnapshot snapshot, InputState input, IReadOnlyList<HostEdit> hostEdits)
    {
        Frame = frame;
        Snapshot = snapshot;
        Input = input;
        HostEdits = hostEdits;
    }

    public long Frame { get; }

    /// <summary>The state at the start of the frame, before its host edits.</summary>
    public StateSnapshot Snapshot { get; internal set; }

    /// <summary>
    /// False for a stale record past the first: its snapshot came from the old timeline, so it is not where the current code
    /// would start that frame. Seeking there recomputes from the last valid snapshot.
    /// </summary>
    public bool SnapshotValid { get; internal set; } = true;

    public InputState Input { get; internal set; }

    /// <summary>Direct state edits from the host (tests, the CLI, the editor) applied before the frame, in order.</summary>
    public IReadOnlyList<HostEdit> HostEdits { get; internal set; }

    public FrameTrace? Trace { get; internal set; }

    /// <summary>Per-variable hashes of the state at the end of the frame.</summary>
    public FrameHash? Hash { get; internal set; }

    /// <summary>The code version (<c>ProgramHost.Version</c>) that computed the frame.</summary>
    public int CodeVersion { get; internal set; }

    /// <summary>Computed with code (or state) that has since changed behind it; replaying recomputes it.</summary>
    public bool Stale { get; internal set; }

    /// <summary>When stale: the hashes of the old timeline, kept to find where the new one diverges.</summary>
    public FrameHash? OldHash { get; internal set; }

    /// <summary>When recomputed after a change: the variables whose hashes differ from the old timeline's.</summary>
    public IReadOnlyList<string>? Diverged { get; internal set; }
}

/// <summary>A direct state edit made by the host between frames. Recorded on the tape so a replay can apply it again.</summary>
public abstract record HostEdit
{
    /// <summary>The variables the edit changes.</summary>
    public abstract IReadOnlyList<string> Variables { get; }

    internal abstract void Apply(RippleRuntime runtime);
}

public sealed record SetGlobalEdit(string Name, object? Value) : HostEdit
{
    public override IReadOnlyList<string> Variables => [Name];
    internal override void Apply(RippleRuntime runtime) => runtime.SetGlobal(Name, Value);
}

public sealed record SetComponentEdit(string Component, int Entity, object? Value) : HostEdit
{
    public override IReadOnlyList<string> Variables => [Component];
    internal override void Apply(RippleRuntime runtime) => runtime.SetComponent(Component, new Entity(Entity), Value);
}

public sealed record SpawnEdit(IReadOnlyDictionary<string, string> ComponentsJson, int Entity) : HostEdit
{
    public override IReadOnlyList<string> Variables => [BuiltinNames.Entities, .. ComponentsJson.Keys];
    internal override void Apply(RippleRuntime runtime) => runtime.SpawnNow(ComponentsJson);
}

public sealed record DestroyEdit(int Entity) : HostEdit
{
    public override IReadOnlyList<string> Variables => [BuiltinNames.Entities];
    internal override void Apply(RippleRuntime runtime) => runtime.DestroyNow(new Entity(Entity));
}

public sealed record ScreenSizeEdit(int Width, int Height) : HostEdit
{
    public override IReadOnlyList<string> Variables => ["ScreenWidth", "ScreenHeight"];
    internal override void Apply(RippleRuntime runtime) => runtime.SetScreenSize(Width, Height);
}

/// <summary>A loop over a stretch of the tape (HISTORY_SPEC H4).</summary>
/// <param name="From">The first frame of the loop: playing starts from the end of the frame before it.</param>
/// <param name="To">The last frame of the loop.</param>
/// <param name="Iteration">Completed passes plus one: 1 during the first pass.</param>
/// <param name="IterationDivergence">How the last completed pass differed from the one before it, if it did.</param>
public sealed record LoopInfo(long From, long To, int Iteration, Divergence? IterationDivergence);

/// <summary>Where a recomputed timeline first differs from the one it replaced.</summary>
/// <param name="Variables">Variables present in both timelines whose values differ at that frame.</param>
/// <param name="OneSided">Variables present in only one timeline (not counted as divergence).</param>
public sealed record Divergence(long Frame, IReadOnlyList<string> Variables, IReadOnlyList<string> OneSided);
