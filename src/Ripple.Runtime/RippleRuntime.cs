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

    /// <summary>Rethrow listener exceptions instead of reporting them and continuing (useful in tests).</summary>
    public bool ThrowOnListenerError { get; init; }
}

/// <summary>What happened during one frame. Consumed by the editor's live overlay.</summary>
public sealed record FrameReport(long Frame, IReadOnlyList<string> Ran, IReadOnlySet<string> Changed, FrameTrace? Trace = null);

/// <summary>Draw-phase hooks supplied by a windowed host.</summary>
public interface IFrameRenderer : IDrawing
{
    void BeginDraw();
    void EndDraw();
}

/// <summary>
/// Runs a compiled program frame by frame (section 5.3). Listener order comes from the analysis;
/// global listeners run only when something they read changed. All state lives in <see cref="State"/>,
/// so a new compiled program can be swapped in at a frame boundary without losing it. The last 600 frames are
/// recorded (HISTORY_SPEC), so the program can be scrubbed back, replayed and re-run with new code.
/// </summary>
public sealed partial class RippleRuntime : IRuntimeServices, IDisposable
{
    private sealed class Scheduled
    {
        public required ListenerDecl Decl { get; init; }
        public required Action Run { get; init; }
        public required int Order { get; init; }

        /// <summary>Variables whose change (by anyone other than this listener) triggers this global listener.</summary>
        public required IReadOnlySet<string> Triggers { get; init; }
        public required IReadOnlySet<string> PreviousTriggers { get; init; }
    }

    private CompiledProgram _program;
    private ProgramBase _instance;
    private List<Scheduled> _schedule = [];
    private IReadOnlySet<string> _previousVariables = new HashSet<string>();
    private CompiledProgram? _pendingSwap;
    private IReadOnlyDictionary<string, string>? _pendingRenames;
    private int? _pendingCodeVersion;
    private bool _runAllGlobals = true;
    private HashSet<string> _carryOver = new(StringComparer.Ordinal);
    private HashSet<string> _changedLastFrame = new(StringComparer.Ordinal);
    private readonly List<RippleDiagnostic> _runtimeDiagnostics = [];
    private readonly HashSet<string> _failedListeners = new(StringComparer.Ordinal);

    /// <summary>Identifies the attached compiled program; snapshots remember it (see <see cref="Restore"/>).</summary>
    private int _programGeneration => _program.Id;

    public RuntimeOptions Options { get; }
    public StateStore State { get; } = new();
    public EntityStore Entities => State.Entities;

    /// <summary>Guards all frame execution and state access. The editor takes it to read values.</summary>
    public object Sync { get; } = new();

    public CompiledProgram Program => _program;
    public ProgramAnalysis Analysis => _program.Analysis;
    public FrameReport? LastFrame { get; private set; }

    /// <summary>The code version (<c>ProgramHost.Version</c>) of the attached program: 0 for the first.</summary>
    public int CodeVersion { get; private set; }

    /// <summary>Raised (under <see cref="Sync"/>) after each frame.</summary>
    public event Action<FrameReport>? FrameCompleted;

    /// <summary>Raised when a pending program swap is applied, with the bind diagnostics.</summary>
    public event Action<IReadOnlyList<RippleDiagnostic>>? Swapped;

    // ---- built-in variables ----
    public float Time { get; private set; }
    public float DeltaTime { get; private set; }
    public long FrameCount { get; private set; }
    public int ScreenWidth { get; private set; }
    public int ScreenHeight { get; private set; }
    public InputState Keys { get; private set; } = InputState.Empty;
    public long RunSeed => Options.RunSeed;
    public IDrawing? Drawing { get; private set; }

    public RippleRuntime(CompiledProgram program, RuntimeOptions? options = null)
    {
        Options = options ?? new RuntimeOptions();
        ScreenWidth = Options.ScreenWidth;
        ScreenHeight = Options.ScreenHeight;
        DeltaTime = Options.DeltaTime;
        _program = program;
        _instance = Attach(program, out var diagnostics);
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
        lock (Sync) { _runtimeDiagnostics.Clear(); _failedListeners.Clear(); }
    }

    // ------------------------------------------------------------------ program attach / hot swap

    private ProgramBase Attach(CompiledProgram program, out IReadOnlyList<RippleDiagnostic> diagnostics)
    {
        var instance = program.CreateInstance();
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

        _previousVariables = program.Analysis.PreviousReadVariables;
        State.ClearPreviousGlobals();
        State.SnapshotPrevious(_previousVariables);

        var order = program.Analysis.Graph.Order.ToList();
        _schedule = program.Analysis.OrderedListeners.Select(l => new Scheduled
        {
            Decl = l,
            Run = instance.__GetListener(l.Name) ?? throw new InvalidOperationException($"Listener '{l.Name}' was not generated."),
            Order = order.IndexOf(l.Name),
            Triggers = l.Reads.ToHashSet(StringComparer.Ordinal),
            PreviousTriggers = l.PreviousReads.ToHashSet(StringComparer.Ordinal),
        }).ToList();
        return instance;
    }

    /// <summary>
    /// Queues a new compiled program; it replaces the current one at the next frame boundary. <paramref name="renames"/>
    /// (old name → new name) moves running state to renamed variables first, so a rename keeps their values.
    /// <paramref name="codeVersion"/> labels the frames it computes (the host passes its reload version).
    /// While the cursor is behind the head, the program is swapped in at the cursor right away and the frames after it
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
                var merged = new Dictionary<string, string>(_pendingRenames ?? new Dictionary<string, string>(), StringComparer.Ordinal);
                foreach (var (from, to) in renames) merged[from] = to;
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
        var next = _pendingSwap;
        _pendingSwap = null;
        var renames = _pendingRenames;
        _pendingRenames = null;
        var version = _pendingCodeVersion ?? CodeVersion + 1;
        _pendingCodeVersion = null;
        if (renames is not null) State.Rename(renames);
        IReadOnlyList<RippleDiagnostic> diagnostics;
        try
        {
            _instance = Attach(next, out diagnostics);
        }
        catch (Exception ex)
        {
            // Binding failed (e.g. an initializer threw). Keep the old program.
            var inner = ex is System.Reflection.TargetInvocationException { InnerException: { } i } ? i : ex;
            _runtimeDiagnostics.Add(new RippleDiagnostic(Severity.Error, Codes.ReloadFailed, $"Reload failed while binding state: {inner.Message}. The previous program keeps running."));
            next.Dispose();
            if (renames is not null) State.Rename(renames.ToDictionary(r => r.Value, r => r.Key)); // the old program keeps the old names
            _instance = Attach(_program, out _);
            return false;
        }
        var old = _program;
        _program = next;
        old.Dispose();
                CodeVersion = version;
        _runAllGlobals = true;
        _lastHash = null;
        _divergence = null;
        _failedListeners.Clear();
        _runtimeDiagnostics.AddRange(diagnostics);
        Swapped?.Invoke(diagnostics);
        return true;
    }

    // ------------------------------------------------------------------ frames

    /// <summary>
    /// Runs one live frame with the given input and records it: built-ins, listeners in topological order, sinks (only if a
    /// renderer is given), then end-of-frame structural changes, snapshots and event clearing. Called while the cursor is
    /// behind the head, it first cuts the tape there (the new frame replaces what came after).
    /// </summary>
    public FrameReport RunFrame(InputState input, IFrameRenderer? renderer = null)
    {
        lock (Sync) return RunLive(input, renderer);
    }

    /// <summary>
    /// Executes one frame on the current state, without recording it. Returns what happened and, when recording, the hash of
    /// the state at the end of the frame.
    /// </summary>
    private (FrameReport Report, FrameHash? Hash) ExecuteFrame(InputState input, IFrameRenderer? renderer)
    {
        var frameStart = Stopwatch.GetTimestamp();
        ApplyPendingSwap();

        // 1. Built-ins.
        // Variable -> who changed it this frame. A listener is not re-triggered by its own writes (self-edges).
        var changed = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (var v in _carryOver) MarkChanged(changed, v, RuntimeChanger);
        _carryOver = new HashSet<string>(StringComparer.Ordinal);
        DeltaTime = Options.DeltaTime;
        Time += DeltaTime;
        foreach (var v in BuiltinNames.ChangeEveryFrame) MarkChanged(changed, v, RuntimeChanger);
        if (!Equals(Keys, input)) MarkChanged(changed, "Keys", RuntimeChanger);
        Keys = input;

        // 2. Listeners.
        var ran = new List<string>();
        var runs = Tracing ? new List<ListenerRun>() : null;
        var runAll = _runAllGlobals;
        _runAllGlobals = false;
        foreach (var s in _schedule)
        {
            if (s.Decl.IsSink) continue;
            var due = runAll || s.Decl.Kind == ListenerKind.PerEntity ||
                      IsTriggered(s, changed) || s.PreviousTriggers.Overlaps(_changedLastFrame);
            if (!due) continue;
            var run = RunTracked(s, changed);
            if (run is not null) runs?.Add(run);
            ran.Add(s.Decl.Name);
        }

        // 3. Sinks.
        var sinkStart = Stopwatch.GetTimestamp();
        var presentMs = renderer is null ? 0 : RunSinks(renderer, ran);
        var sinkMs = renderer is null ? 0 : Stopwatch.GetElapsedTime(sinkStart).TotalMilliseconds - presentMs;

        // 4. End of frame.
        var endStart = Stopwatch.GetTimestamp();
        var emitted = runs is null ? null : EmittedEvents(out _payloads);
        var structural = State.ApplyStructuralChanges();
        foreach (var v in structural) MarkChanged(changed, v, RuntimeChanger);
        _carryOver.UnionWith(structural);
        var changedNames = changed.Keys.ToHashSet(StringComparer.Ordinal);
        // The hash sees this frame's events, so it is taken before they are cleared.
        var hash = Recording ? _hasher.Hash(State, changedNames, _lastHash) : null;
        _lastHash = hash;
        State.SnapshotPrevious(_previousVariables);
        State.ClearEvents();

        FrameTrace? trace = null;
        if (runs is not null)
        {
            var end = new EndOfFrameTrace(State.LastSpawned, State.LastDestroyed, emitted!, Stopwatch.GetElapsedTime(endStart).TotalMilliseconds)
            {
                Payloads = _payloads,
            };
            trace = new FrameTrace(FrameCount, Stopwatch.GetElapsedTime(frameStart).TotalMilliseconds - presentMs, runs, sinkMs, end,
                changedNames.Order(StringComparer.Ordinal).ToList());
        }
        _payloads = null;

        var report = new FrameReport(FrameCount, ran, changedNames, trace);
        _changedLastFrame = changedNames;
        FrameCount++;
        LastFrame = report;
        FrameCompleted?.Invoke(report);
        return (report, hash);
    }

    /// <summary>
    /// Runs the sinks between BeginDraw and EndDraw. Returns the time spent in EndDraw: a windowed host presents
    /// the frame there and waits for the next display tick, which is not program time and must not count
    /// against the frame budget.
    /// </summary>
    private double RunSinks(IFrameRenderer renderer, List<string>? ran)
    {
        renderer.BeginDraw();
        Drawing = renderer;
        try
        {
            foreach (var s in _schedule.Where(s => s.Decl.IsSink))
            {
                Invoke(s);
                ran?.Add(s.Decl.Name);
            }
        }
        finally
        {
            Drawing = null;
        }
        var present = Stopwatch.GetTimestamp();
        renderer.EndDraw();
        return Stopwatch.GetElapsedTime(present).TotalMilliseconds;
    }

    /// <summary>Most event payloads a frame trace keeps per event (the rest are only counted).</summary>
    public const int MaxPayloadsPerEvent = 256;

    private IReadOnlyDictionary<string, IReadOnlyList<object?>>? _payloads;

    /// <summary>How many items each event got this frame, and references to the first <see cref="MaxPayloadsPerEvent"/> of them.</summary>
    private Dictionary<string, int> EmittedEvents(out IReadOnlyDictionary<string, IReadOnlyList<object?>>? payloads)
    {
        var emitted = new Dictionary<string, int>(StringComparer.Ordinal);
        Dictionary<string, IReadOnlyList<object?>>? kept = null;
        foreach (var (name, slot) in State.EventQueues)
        {
            if (slot.Queue.Count == 0) continue;
            emitted[name] = slot.Queue.Count;
            kept ??= new Dictionary<string, IReadOnlyList<object?>>(StringComparer.Ordinal);
            kept[name] = slot.Queue.Items.Take(MaxPayloadsPerEvent).ToArray();
        }
        payloads = kept;
        return emitted;
    }

    /// <summary>
    /// Runs a listener, adds the variables it actually changed to <paramref name="changed"/>, and (when tracing)
    /// returns what it did.
    /// </summary>
    private ListenerRun? RunTracked(Scheduled s, Dictionary<string, HashSet<string>> changed)
    {
        var writes = s.Decl.Writes;
        var before = new Dictionary<string, object?>(writes.Count, StringComparer.Ordinal);
        foreach (var w in writes) before[w] = Fingerprint(w);
        Observer?.BeforeListener(s.Decl, s.Order);
        var start = Stopwatch.GetTimestamp();
        Invoke(s);
        var durationMs = Stopwatch.GetElapsedTime(start).TotalMilliseconds;

        var counts = Tracing ? new Dictionary<string, long>(StringComparer.Ordinal) : null;
        foreach (var w in writes)
        {
            var after = Fingerprint(w);
            if (Equals(before[w], after)) continue;
            MarkChanged(changed, w, s.Decl.Name);
            // Globals change once; tables, events and Entities count changed values, emits, spawns/destroys.
            if (counts is not null)
                counts[w] = State.Globals.ContainsKey(w) ? 1 : Math.Max(1, Convert.ToInt64(after) - Convert.ToInt64(before[w]));
        }
        Observer?.AfterListener(s.Decl, s.Order);
        if (counts is null) return null;
        int? entities = s.Decl.Kind == ListenerKind.PerEntity ? _instance.__EntitiesProcessed : null;
        return new ListenerRun(s.Decl.Name, s.Order, durationMs, entities, counts);
    }

    /// <summary>Sees each listener run of a sandbox replay (HISTORY_SPEC H5). Null in live runs.</summary>
    internal IListenerObserver? Observer { get; set; }

    // ------------------------------------------------------------------ tracing

    /// <summary>Record a <see cref="FrameTrace"/> for every frame (on by default; see DECISIONS.md for its cost).</summary>
    public bool Tracing { get; set; } = true;

    /// <summary>Recent frame traces, oldest first (from the history: the last 600 frames up to the head).</summary>
    public IReadOnlyList<FrameTrace> Traces
    {
        get { lock (Sync) return Records().Select(r => r.Trace).OfType<FrameTrace>().ToList(); }
    }

    public FrameTrace? FindTrace(long frame)
    {
        lock (Sync) return Record(frame)?.Trace;
    }

    private const string RuntimeChanger = "$runtime";

    private static void MarkChanged(Dictionary<string, HashSet<string>> changed, string variable, string by)
    {
        if (!changed.TryGetValue(variable, out var set)) changed[variable] = set = new HashSet<string>(StringComparer.Ordinal);
        set.Add(by);
    }

    private static bool IsTriggered(Scheduled s, Dictionary<string, HashSet<string>> changed)
    {
        foreach (var t in s.Triggers)
            if (changed.TryGetValue(t, out var by) && (by.Count > 1 || !by.Contains(s.Decl.Name)))
                return true;
        return false;
    }

    /// <summary>A value that differs exactly when the variable changed.</summary>
    private object? Fingerprint(string variable)
    {
        if (State.Globals.TryGetValue(variable, out var g)) return g.Box.Value;
        if (State.Tables.TryGetValue(variable, out var t)) return t.Table.Version;
        if (State.EventQueues.TryGetValue(variable, out var e)) return e.Queue.Count;
        if (variable == BuiltinNames.Entities) return Entities.Version;
        return null;
    }

    private void Invoke(Scheduled s)
    {
        try
        {
            s.Run();
        }
        catch (Exception ex) when (!Options.ThrowOnListenerError)
        {
            if (_failedListeners.Add(s.Decl.Name))
            {
                var frame = ex.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains(s.Decl.Fragment + ".cs"))?.Trim();
                _runtimeDiagnostics.Add(new RippleDiagnostic(Severity.Error, Codes.RuntimeError,
                    $"{ex.GetType().Name} in '{s.Decl.Name}' on frame {FrameCount}: {ex.Message}{(frame is null ? "" : $" ({frame})")}",
                    s.Decl.Fragment));
            }
        }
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
            if (width != ScreenWidth) _carryOver.Add("ScreenWidth");
            if (height != ScreenHeight) _carryOver.Add("ScreenHeight");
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
            if (!_borrowedProgram) _program.Dispose();
        }
    }
}

/// <summary>Sees each listener run of a sandbox replay, around the run (HISTORY_SPEC H5).</summary>
internal interface IListenerObserver
{
    void BeforeListener(ListenerDecl listener, int order);
    void AfterListener(ListenerDecl listener, int order);
}
