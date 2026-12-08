using System.Diagnostics;
using Ripple.Builtins;
using Ripple.Compiler;
using Ripple.Core;

namespace Ripple.Runtime;

public sealed record RuntimeOptions
{
    /// <summary>The built-in RunSeed: the program's only source of real entropy (random for windowed runs, 0 headless).</summary>
    public long RunSeed { get; init; }

    public int ScreenWidth { get; init; } = 800;
    public int ScreenHeight { get; init; } = 600;

    /// <summary>Fixed timestep. A fixed step keeps runs deterministic.</summary>
    public float DeltaTime { get; init; } = 1f / 60f;

    /// <summary>Rethrow function exceptions instead of reporting them and continuing (useful in tests).</summary>
    public bool ThrowOnListenerError { get; init; }

    /// <summary>
    /// Order functions that are free to run in any order by reversed name instead of by name (TRIGGERS_SPEC 5.1: results must
    /// not depend on it; tests use this to check).
    /// </summary>
    public bool ReverseTiebreak { get; init; }
}

/// <summary>What happened during one instant. Consumed by the editor's live overlay.</summary>
public sealed record FrameReport(long Frame, IReadOnlyList<string> Ran, IReadOnlySet<string> Changed, FrameTrace? Trace = null);

/// <summary>Draw hooks supplied by a windowed host.</summary>
public interface IFrameRenderer : IDrawing
{
    void BeginDraw();
    void EndDraw();
}

/// <summary>
/// Runs a compiled program one instant at a time (TRIGGERS_SPEC 2): the world writes its inputs, functions run in schedule
/// order when their triggers fire, writes settle and commit, the world draws <c>Screen</c>, then spawns and destroys apply.
/// All state lives in <see cref="State"/>, so a new compiled program can be swapped in between instants without losing it.
/// The last 600 instants are recorded (HISTORY_SPEC), so the program can be scrubbed back, replayed and re-run with new code.
/// </summary>
public sealed partial class RippleRuntime : IRuntimeServices, IDisposable
{
    private sealed class Scheduled
    {
        public required ListenerDecl Decl { get; init; }
        public required Action<Invocation> Run { get; init; }
        public required int Order { get; init; }
    }

    /// <summary>A definition in the schedule (REACTIONS_SPEC 3.2): recomputed when something it reads was written or changed.</summary>
    private sealed class DefinitionStep
    {
        public required DefinitionDecl Decl { get; init; }
        public required IVariable Target { get; init; }
        public Func<object?>? Evaluate { get; init; }
        public Func<Entity, object?>? EvaluateFor { get; init; }
        public Func<IReadOnlyList<Entity>>? Domain { get; init; }
        public required int Order { get; init; }
    }

    private CompiledProgram _program;
    private ProgramBase _instance;

    /// <summary>The reactions, in schedule order.</summary>
    private List<Scheduled> _schedule = [];

    /// <summary>Reactions and definitions, in schedule order.</summary>
    private List<object> _steps = [];
    private CompiledProgram? _pendingSwap;
    private IReadOnlyDictionary<string, string>? _pendingRenames;
    private int? _pendingCodeVersion;
    private readonly List<RippleDiagnostic> _runtimeDiagnostics = [];
    private readonly HashSet<string> _failedListeners = new(StringComparer.Ordinal);
    private readonly HashSet<string> _reportedConflicts = new(StringComparer.Ordinal);

    /// <summary>Identifies the attached compiled program; snapshots remember it (see <see cref="Restore"/>).</summary>
    private int _programGeneration => _program.Id;

    public RuntimeOptions Options { get; }
    public StateStore State { get; } = new();
    public EntityStore Entities => State.Entities;

    /// <summary>Guards all instant execution and state access. The editor takes it to read values.</summary>
    public object Sync { get; } = new();

    public CompiledProgram Program => _program;
    public ProgramAnalysis Analysis => _program.Analysis;
    public FrameReport? LastFrame { get; private set; }

    /// <summary>The code version (<c>ProgramHost.Version</c>) of the attached program: 0 for the first.</summary>
    public int CodeVersion { get; private set; }

    /// <summary>Raised (under <see cref="Sync"/>) after each instant.</summary>
    public event Action<FrameReport>? FrameCompleted;

    /// <summary>Raised when a pending program swap is applied, with the bind diagnostics.</summary>
    public event Action<IReadOnlyList<RippleDiagnostic>>? Swapped;

    // ---- the world's inputs
    public float Time { get; private set; }
    public float DeltaTime { get; private set; }
    public long FrameCount { get; private set; }
    public int ScreenWidth { get; private set; }
    public int ScreenHeight { get; private set; }
    public bool Started { get; private set; }

    /// <summary>The keys of the last instant (the key variables).</summary>
    public InputState Keys { get; private set; } = InputState.Empty;
    public long RunSeed => Options.RunSeed;
    public bool KeyDown(Key key) => Keys.Down(key);


    // ---- the world's output
    /// <summary>What the window shows: the settled draw list of the last instant.</summary>
    public GlobalVar<DrawList> Screen { get; } = new(BuiltinNames.Screen, DrawList.Empty);

    /// <summary>Measures text for <c>MeasureText</c>; the window host sets its font's measure. Without one, an estimate.</summary>
    public Func<string, int, int>? TextMeasure { get; set; }

    public int MeasureText(string text, int fontSize) =>
        TextMeasure?.Invoke(text, fontSize) ?? (int)MathF.Round(text.Length * fontSize * 0.55f);

    public RippleRuntime(CompiledProgram program, RuntimeOptions? options = null)
    {
        Options = options ?? new RuntimeOptions();
        ScreenWidth = Options.ScreenWidth;
        ScreenHeight = Options.ScreenHeight;
        DeltaTime = Options.DeltaTime;
        State.Sink = this;
        Screen.Sink = this;
        _program = program;
        _instance = Attach(program, out IReadOnlyList<RippleDiagnostic>? diagnostics);
        _runtimeDiagnostics.AddRange(diagnostics);
        _headState = Capture();
    }

    /// <summary>Runtime errors and reload warnings, most recent last.</summary>
    public IReadOnlyList<RippleDiagnostic> RuntimeDiagnostics
    {
        get { lock (Sync) return _runtimeDiagnostics.ToList(); }
    }

    public void ClearRuntimeDiagnostics()
    {
        lock (Sync) { _runtimeDiagnostics.Clear(); _failedListeners.Clear(); _reportedConflicts.Clear(); }
    }

    // ------------------------------------------------------------------ program attach / hot swap

    private ProgramBase Attach(CompiledProgram program, out IReadOnlyList<RippleDiagnostic> diagnostics)
    {
        ProgramBase instance = program.CreateInstance();
        instance.__Runtime = this;
        State.BeginBind();
        try
        {
            instance.__Bind(State);
        }
        catch
        {
            State.AbortBind();
            throw;
        }
        diagnostics = State.EndBind();
        PrepareSchedule(program.Analysis);

        ProgramAnalysis analysis = program.Analysis;
        List<string> order = analysis.Graph.Order.ToList();
        IReadOnlyList<string> schedule = Options.ReverseTiebreak
            ? Schedule.Order(Schedule.Items(analysis.Listeners.Values, analysis.Definitions.Values), Comparer<string>.Create((a, b) => string.CompareOrdinal(b, a)))
            : order;
        _steps = [];
        _schedule = [];
        foreach (string id in schedule)
        {
            if (analysis.Listeners.TryGetValue(id, out ListenerDecl? f))
            {
                Scheduled step = new Scheduled
                {
                    Decl = f,
                    Run = instance.__GetFunction(f.Name) ?? throw new InvalidOperationException($"Reaction '{f.Name}' was not generated."),
                    Order = order.IndexOf(f.Name),
                };
                _schedule.Add(step);
                _steps.Add(step);
            }
            else if (analysis.Definitions.TryGetValue(id, out DefinitionDecl? d))
            {
                _steps.Add(new DefinitionStep
                {
                    Decl = d,
                    Target = d.Variable == BuiltinNames.Screen ? Screen
                        : d.PerEntity ? State.Tables[d.Variable].Table : State.Globals[d.Variable].Cell,
                    Evaluate = d.PerEntity ? null : instance.__GetDefinition(d.Variable),
                    EvaluateFor = d.PerEntity ? instance.__GetPerEntityDefinition(d.Variable) : null,
                    Domain = d.PerEntity ? instance.__GetDefinitionDomain(d.Variable) : null,
                    Order = order.IndexOf(d.Variable),
                });
            }
        }

        // Globals that came into existence count as written and changed in the next instant (REACTIONS_SPEC 3.4). Before the
        // first instant, every global does anyway.
        if (Started)
            foreach (string? name in State.Initialized.Where(n => !analysis.Definitions.ContainsKey(n)))
                _pending.Add(new PendingTrigger(name, null, null, State.Globals[name].Cell.Committed, "$init", Write: true, Change: true));
        // Definitions are computed now, so reads see them from the first instant on; new or changed ones are delivered.
        instance.__Runtime = this;
        PrimeDefinitions(deliver: Started, State.Initialized.ToHashSet(StringComparer.Ordinal));
        return instance;
    }

    /// <summary>
    /// Queues a new compiled program; it replaces the current one at the next instant boundary. <paramref name="renames"/>
    /// (old name → new name) moves running state to renamed variables first, so a rename keeps their values.
    /// <paramref name="codeVersion"/> labels the instants it computes (the host passes its reload version).
    /// While the cursor is behind the head, the program is swapped in at the cursor right away and the instants after it
    /// become stale (HISTORY_SPEC H4).
    /// </summary>
    public void RequestSwap(CompiledProgram program, IReadOnlyDictionary<string, string>? renames = null, int? codeVersion = null)
    {
        lock (Sync)
        {
            _pendingSwap?.Dispose();
            _pendingSwap = program;
            _pendingCodeVersion = codeVersion;
            if (renames is { Count: > 0 })
            {
                // Renames still waiting from a swap this one replaces are kept, then these applied after them.
                Dictionary<string, string> merged = new Dictionary<string, string>(_pendingRenames ?? new Dictionary<string, string>(), StringComparer.Ordinal);
                foreach ((string? from, string? to) in renames) merged[from] = to;
                _pendingRenames = merged;
            }
            if (Recording && _cursor < _head) SwapBehindHead();
        }
        NotifyControl();
    }

    public bool HasPendingSwap
    {
        get { lock (Sync) return _pendingSwap is not null; }
    }

    /// <summary>Attaches the pending program to the current state. Returns false if there was none or binding failed.</summary>
    private bool ApplyPendingSwap()
    {
        if (_pendingSwap is null) return false;
        CompiledProgram next = _pendingSwap;
        _pendingSwap = null;
        IReadOnlyDictionary<string, string>? renames = _pendingRenames;
        _pendingRenames = null;
        int version = _pendingCodeVersion ?? CodeVersion + 1;
        _pendingCodeVersion = null;
        if (renames is not null) State.Rename(renames);
        IReadOnlyList<RippleDiagnostic> diagnostics;
        int pendingBefore = _pending.Count;
        try
        {
            _instance = Attach(next, out diagnostics);
        }
        catch (Exception ex)
        {
            // Binding failed (e.g. an initializer threw). Keep the old program.
            Exception inner = ex is System.Reflection.TargetInvocationException { InnerException: { } i } ? i : ex;
            _runtimeDiagnostics.Add(new RippleDiagnostic(Severity.Error, Codes.ReloadFailed, $"Reload failed while binding state: {inner.Message}. The previous program keeps running."));
            next.Dispose();
            if (renames is not null) State.Rename(renames.ToDictionary(r => r.Value, r => r.Key)); // the old program keeps the old names
            _pending.RemoveRange(pendingBefore, _pending.Count - pendingBefore);
            _instance = Attach(_program, out _);
            return false;
        }
        CompiledProgram old = _program;
        _program = next;
        old.Dispose();
        CodeVersion = version;
        _lastHash = null;
        _divergence = null;
        _failedListeners.Clear();
        _reportedConflicts.Clear();
        _runtimeDiagnostics.AddRange(diagnostics);
        Swapped?.Invoke(diagnostics);
        return true;
    }

    // ------------------------------------------------------------------ instants

    /// <summary>
    /// Runs one live instant with the given input and records it. Called while the cursor is behind the head, it first cuts
    /// the tape there (the new instant replaces what came after).
    /// </summary>
    public FrameReport RunFrame(InputState input, IFrameRenderer? renderer = null)
    {
        lock (Sync) return RunLive(input, renderer);
    }

    /// <summary>Draws the committed <c>Screen</c> (the last instant's) without running anything.</summary>
    private double Render(IFrameRenderer renderer)
    {
        renderer.BeginDraw();
        Screen.Value.Render(renderer);
        long present = Stopwatch.GetTimestamp();
        renderer.EndDraw();
        return Stopwatch.GetElapsedTime(present).TotalMilliseconds;
    }

    // ------------------------------------------------------------------ tracing

    /// <summary>Record a <see cref="FrameTrace"/> for every instant (on by default; see DECISIONS.md for its cost).</summary>
    public bool Tracing { get; set; } = true;

    /// <summary>Every committed change, the last few thousand per variable: the long history (see <see cref="ChangeLog"/>).</summary>
    public ChangeLog Changes { get; } = new();

    /// <summary>Recent traces, oldest first (from the history: the last 600 instants up to the head).</summary>
    public IReadOnlyList<FrameTrace> Traces
    {
        get { lock (Sync) return Records().Select(r => r.Trace).OfType<FrameTrace>().ToList(); }
    }

    public FrameTrace? FindTrace(long frame)
    {
        lock (Sync) return Record(frame)?.Trace;
    }

    // ------------------------------------------------------------------ IRuntimeServices

    public Entity Spawn() => Entities.Spawn();

    public void Destroy(Entity e) => Entities.Destroy(e);

    public void SetScreenSize(int width, int height)
    {
        lock (Sync)
        {
            if (width == ScreenWidth && height == ScreenHeight) return;
            BeforeHostEdit();
            if (width != ScreenWidth) Touched("ScreenWidth", null, ScreenWidth, width);
            if (height != ScreenHeight) Touched("ScreenHeight", null, ScreenHeight, height);
            ScreenWidth = width;
            ScreenHeight = height;
            RecordEdit(new ScreenSizeEdit(width, height));
        }
    }

    public void Dispose()
    {
        lock (Sync)
        {
            _pendingSwap?.Dispose();
            _pendingSwap = null;
            _program.Dispose();
        }
    }
}
