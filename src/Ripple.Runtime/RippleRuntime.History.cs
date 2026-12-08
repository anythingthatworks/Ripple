using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Runtime;

/// <summary>The history as the editor shows it (HISTORY_SPEC H7 <c>GET /api/history</c>).</summary>
public sealed record HistoryInfo(
    long Oldest, long Head, long Cursor, PlaybackMode Mode, float Speed, LoopInfo? Loop, long? Cut, Divergence? Divergence,
    bool EndOfRecording, int CodeVersion, IReadOnlyList<HistoryFrame> Frames);

/// <param name="Stale">Computed with code (or state) that changed behind it: drawn as a ghost until it is recomputed.</param>
/// <param name="Diverged">Recomputed after a change, and different from the old timeline.</param>
public sealed record HistoryFrame(long Frame, double DurationMs, int CodeVersion, bool Stale, bool Diverged);

/// <summary>
/// The 10-second memory (HISTORY_SPEC H2–H4): a ring of the last 600 frame records, the cursor, playback modes, the time
/// scale, take-over, replays with new code and loops. Everything runs under <see cref="Sync"/>.
/// </summary>
public sealed partial class RippleRuntime
{
    private readonly FrameRecord?[] _ring = new FrameRecord?[TraceBuffer.DefaultCapacity];
    private long _oldest;
    private long _head = -1;
    private long _cursor = -1;

    /// <summary>The state at the end of the head frame, before any host edits made since.</summary>
    private StateSnapshot _headState;
    private bool _headStateValid = true;

    /// <summary>Host edits applied since the current state was reached; they belong to the next frame computed from it.</summary>
    private readonly List<HostEdit> _pendingEdits = [];

    /// <summary>Edits pending at the head while the cursor is elsewhere; put back when it returns.</summary>
    private List<HostEdit>? _headPendingEdits;

    private int _replaying;
    private int _editDepth;
    private FrameHash? _lastHash;
    private readonly StateHasher _hasher = new();
    private bool _recording = true;

    private PlaybackMode _mode = PlaybackMode.Live;
    private int _ticksPerFrame = 1;
    private int _framesPerTick = 1;
    private int _ticks;
    private int _pendingSteps;
    private bool _endOfRecording;
    private long? _cut;
    private Divergence? _divergence;
    private LoopState? _loop;
    private bool _controlChanged;

    private sealed class LoopState(long from, long to)
    {
        public long From { get; } = from;
        public long To { get; } = to;
        public int Iteration { get; set; } = 1;
        public Dictionary<long, FrameHash> Current { get; set; } = [];
        public Dictionary<long, FrameHash>? Previous { get; set; }
        public Divergence? IterationDivergence { get; set; }

        /// <summary>Re-recording: live input replaces the tape from the click to the loop's end.</summary>
        public bool Recording { get; set; }

        /// <summary>The loop's records, kept even after they leave the ring.</summary>
        public Dictionary<long, FrameRecord> Pinned { get; } = [];

        public LoopInfo Info => new(From, To, Iteration, IterationDivergence);
    }

    /// <summary>Record snapshots, input and hashes for every frame (on by default). Off, there is no history to scrub.</summary>
    public bool Recording
    {
        get => _recording;
        set
        {
            lock (Sync)
            {
                if (value == _recording) return;
                _recording = value;
                Array.Clear(_ring);
                _oldest = FrameCount;
                _head = _cursor = FrameCount - 1;
                _pendingEdits.Clear();
                _headPendingEdits = null;
                _lastHash = null;
                _loop = null;
                if (value) _headState = Capture();
            }
        }
    }

    /// <summary>While paused, hosts stop advancing frames (see <see cref="Advance"/>).</summary>
    public bool Paused
    {
        get { lock (Sync) return _mode == PlaybackMode.Paused; }
    }

    public PlaybackMode Mode
    {
        get { lock (Sync) return _mode; }
    }

    /// <summary>The newest computed frame (-1 before the first).</summary>
    public long Head
    {
        get { lock (Sync) return _head; }
    }

    /// <summary>The frame whose end state is current: the one on screen. In live play it is the head.</summary>
    public long Cursor
    {
        get { lock (Sync) return _cursor; }
    }

    /// <summary>The oldest frame still recorded (the cursor can go back this far).</summary>
    public long Oldest
    {
        get { lock (Sync) return _head < _oldest ? _head : _oldest; }
    }

    /// <summary>The time scale: 8, 4 or 2 (several frames a tick, to get somewhere faster), 1, 0.5, 0.25 or 0.1.</summary>
    public float Speed
    {
        get { lock (Sync) return _framesPerTick > 1 ? _framesPerTick : 1f / _ticksPerFrame; }
    }

    public static readonly IReadOnlyList<float> Speeds = [8f, 4f, 2f, 1f, 0.5f, 0.25f, 0.1f];

    /// <summary>Raised (outside the lock) when the mode, cursor, speed or loop changes.</summary>
    public event Action? ControlChanged;

    private void Changed() => _controlChanged = true;

    /// <summary>Raises <see cref="ControlChanged"/> if something changed; called after the lock is released.</summary>
    private void NotifyControl()
    {
        bool changed;
        lock (Sync)
        {
            changed = _controlChanged;
            _controlChanged = false;
        }
        if (changed) ControlChanged?.Invoke();
    }

    // ------------------------------------------------------------------ records

    private int Capacity => _ring.Length;

    /// <summary>The record of a frame, or null if it is not (or no longer) recorded.</summary>
    public FrameRecord? Record(long frame)
    {
        lock (Sync)
        {
            if (frame >= _oldest && frame <= _head) return _ring[frame % Capacity];
            return _loop is not null && _loop.Pinned.TryGetValue(frame, out FrameRecord? pinned) ? pinned : null;
        }
    }

    /// <summary>The recorded frames, oldest first.</summary>
    public IReadOnlyList<FrameRecord> Records()
    {
        lock (Sync)
        {
            List<FrameRecord> list = new List<FrameRecord>((int)Math.Max(0, _head - _oldest + 1));
            for (long f = _oldest; f <= _head; f++)
                if (_ring[f % Capacity] is { } r) list.Add(r);
            return list;
        }
    }

    private void Append(FrameRecord record)
    {
        if (_head < _oldest || record.Frame != _head + 1) _oldest = record.Frame; // first record, or the ring restarts
        else if (record.Frame - _oldest >= Capacity) _oldest = record.Frame - Capacity + 1;
        _ring[record.Frame % Capacity] = record;
    }

    private bool IsCurrent(FrameRecord record) => !record.Stale && record.CodeVersion == CodeVersion;

    // ------------------------------------------------------------------ snapshots

    /// <summary>The whole state now, at an instant boundary (HISTORY_SPEC H2).</summary>
    public StateSnapshot Capture()
    {
        lock (Sync)
        {
            (StateSnapshot.GlobalValue[]? globals, StateSnapshot.TableValue[]? tables, EntitySnapshot? entities) = State.Capture();
            return new StateSnapshot
            {
                Globals = globals, Tables = tables, Entities = entities,
                Time = Time, FrameCount = FrameCount, Keys = Keys, ScreenWidth = ScreenWidth, ScreenHeight = ScreenHeight,
                Started = Started, Screen = (DrawList)Screen.Committed!, Pending = _pending.ToArray(),
                ProgramGeneration = _programGeneration,
            };
        }
    }

    /// <summary>
    /// Replaces the state with a snapshot and re-attaches the current program the way a hot reload does: values from an
    /// older program are migrated, new variables initialized (they count as changed next instant), removed ones dropped and
    /// retyped ones reinitialized (RP018). A snapshot taken under the current program is put back in place, without re-binding.
    /// </summary>
    public void Restore(StateSnapshot snapshot)
    {
        lock (Sync)
        {
            bool sameProgram = snapshot.ProgramGeneration == _programGeneration;
            if (sameProgram) State.RestoreInPlace(snapshot);
            else State.ReplaceWith(snapshot);
            Time = snapshot.Time;
            FrameCount = snapshot.FrameCount;
            Keys = snapshot.Keys;
            ScreenWidth = snapshot.ScreenWidth;
            ScreenHeight = snapshot.ScreenHeight;
            Started = snapshot.Started;
            Screen.Committed = snapshot.Screen;
            Screen.ClearOwn();
            _pending = snapshot.Pending.ToList();
            if (sameProgram) return;

            // A hot reload into the past.
            _instance = Attach(_program, out IReadOnlyList<RippleDiagnostic>? diagnostics);
            _lastHash = null;
            foreach (RippleDiagnostic d in diagnostics)
                if (!_runtimeDiagnostics.Contains(d)) _runtimeDiagnostics.Add(d);
        }
    }

    /// <summary>The state at the end of a frame, or null if it is not recorded.</summary>
    public StateSnapshot? StateAt(long frame)
    {
        lock (Sync)
        {
            if (frame == _head) return _headStateValid ? _headState : null;
            if (frame == _cursor) return Capture();
            FrameRecord? next = Record(frame + 1);
            return next is { SnapshotValid: true } ? next.Snapshot : null;
        }
    }

    // ------------------------------------------------------------------ computing frames

    /// <summary>Runs a new frame at the head with live input, and records it.</summary>
    private FrameReport RunLive(InputState input, IFrameRenderer? renderer)
    {
        if (!_recording)
        {
            FrameReport unrecorded = ExecuteFrame(input, renderer).Report;
            _head = _cursor = unrecorded.Frame;
            return unrecorded;
        }
        if (_cursor < _head) Cut();
        StateSnapshot start = _headState;
        HostEdit[] edits = _pendingEdits.Count == 0 ? [] : [.. _pendingEdits];
        _pendingEdits.Clear();
        _headPendingEdits = null;
        (FrameReport? report, FrameHash? hash) = ExecuteFrame(input, renderer);
        Append(new FrameRecord(report.Frame, start, input, edits) { Trace = report.Trace, Hash = hash, CodeVersion = CodeVersion });
        _head = _cursor = report.Frame;
        _headState = Capture();
        _headStateValid = true;
        CheckWatches(report.Frame);
        return report;
    }

    /// <summary>
    /// Computes the frame after the cursor again from its record: its snapshot, host edits and input (or
    /// <paramref name="liveInput"/> when re-recording a loop). With unchanged code the hash must match the recorded one
    /// (RP102 otherwise); after a change the record is replaced and compared with the old timeline.
    /// </summary>
    private FrameReport RecomputeNext(IFrameRenderer? renderer, InputState? liveInput = null)
    {
        FrameRecord record = Record(_cursor + 1) ?? throw new InvalidOperationException($"Frame {_cursor + 1} is not recorded.");
        bool compareOnly = IsCurrent(record) && liveInput is null;
        // The snapshot is where this timeline starts the frame (pending edits were made on top of the one already there).
        if (_pendingEdits.Count == 0) record.Snapshot = Capture();
        record.SnapshotValid = true;
        HostEdit[] pending = [.. _pendingEdits];
        _pendingEdits.Clear();
        _replaying++;
        try
        {
            foreach (HostEdit edit in record.HostEdits) edit.Apply(this);
        }
        finally
        {
            _replaying--;
        }
        if (pending.Length > 0) record.HostEdits = [.. pending, .. record.HostEdits];
        if (liveInput is not null) record.Input = liveInput;

        FrameHash? expected = record.Hash;
        (FrameReport? report, FrameHash? hash) = ExecuteFrame(record.Input, renderer);
        record.Trace = report.Trace;
        if (compareOnly)
        {
            if (expected is not null && hash is not null && expected.Combined != hash.Combined)
                ReportNondeterminism(record.Frame, hash.DifferencesFrom(expected));
        }
        else
        {
            FrameHash? old = record.Stale ? record.OldHash : expected;
            if (old is not null && hash is not null)
            {
                record.Diverged = hash.DifferencesFrom(old);
                if (_divergence is null && record.Diverged.Count > 0)
                {
                    _divergence = new Divergence(record.Frame, record.Diverged, hash.OnlyOneSide(old));
                    Changed();
                }
            }
            record.Stale = false;
            record.OldHash = null;
        }
        record.Hash = hash;
        record.CodeVersion = CodeVersion;
        _cursor = record.Frame;
        if (_cursor == _head)
        {
            _headState = Capture();
            _headStateValid = true;
        }
        return report;
    }

    private void ReportNondeterminism(long frame, IReadOnlyList<string> variables)
    {
        string names = variables.Count == 0 ? "the combined state" : string.Join(", ", variables);
        _runtimeDiagnostics.Add(new RippleDiagnostic(Severity.Error, Codes.Nondeterminism,
            $"Nondeterminism at frame {frame} in {names}: replaying it with unchanged code gave different values. Something in the program depends on more than its state and input (check RP024 warnings)."));
        _mode = PlaybackMode.Paused;
        _pendingSteps = 0;
        Changed();
    }

    /// <summary>Marks every frame after <paramref name="frame"/> stale, keeping their hashes as the old timeline.</summary>
    private void InvalidateAfter(long frame)
    {
        Changes.TruncateAfter(frame);
        for (long f = frame + 1; f <= _head; f++)
        {
            if (Record(f) is not { } r) continue;
            if (!r.Stale) r.OldHash = r.Hash;
            r.Stale = true;
            if (f > frame + 1) r.SnapshotValid = false;
        }
        if (_head > frame) _headStateValid = false;
        _divergence = null;
        Changed();
    }

    /// <summary>Drops every record after the cursor: the cursor becomes the head, and new frames are recorded from there.</summary>
    private void Cut()
    {
        FrameRecord? next = Record(_cursor + 1);
        for (long f = _cursor + 1; f <= _head; f++) _ring[f % Capacity] = null;
        // The head state is the state before pending edits: the next record's snapshot when edits were made here.
        _headState = _pendingEdits.Count > 0 && next is { SnapshotValid: true } ? next.Snapshot : Capture();
        _headStateValid = true;
        _headPendingEdits = null;
        if (_head > _cursor) _cut = _cursor;
        _head = _cursor;
        if (_head < _oldest) _oldest = _head + 1;
        if (_loop is not null && _loop.To > _cursor) _loop = null;
        _divergence = null;
        Changed();
    }

    /// <summary>A reload while the cursor is behind the head: the new program is attached at the cursor (H4).</summary>
    private void SwapBehindHead()
    {
        if (_loop is not null && _mode == PlaybackMode.Loop) MoveTo(_loop.From - 1, applySwap: false);
        FrameRecord next = Record(_cursor + 1)!;
        if (_pendingEdits.Count > 0)
        {
            // Edits made here go on the tape of the next frame, and the state goes back to before them.
            next.HostEdits = [.. _pendingEdits, .. next.HostEdits];
            _pendingEdits.Clear();
            Restore(next.Snapshot);
        }
        if (!ApplyPendingSwap()) return;
        next.Snapshot = Capture();
        next.SnapshotValid = true;
        InvalidateAfter(_cursor);
        if (_loop is not null)
        {
            _loop.Current = [];
            _loop.Recording = false;
        }
    }

    // ------------------------------------------------------------------ moving the cursor

    /// <summary>
    /// Moves the cursor to a frame: restores its end state, or recomputes forward when the frames in between were computed
    /// with other code. A pending program is then swapped in there.
    /// </summary>
    private void MoveTo(long frame, bool applySwap = true)
    {
        if (frame != _cursor)
        {
            if (_pendingEdits.Count > 0)
            {
                if (_cursor == _head) _headPendingEdits = [.. _pendingEdits];
                else if (Record(_cursor + 1) is { } next)
                {
                    // Edits made here go on the next frame's tape, and the state goes back to before them.
                    next.HostEdits = [.. _pendingEdits, .. next.HostEdits];
                    _pendingEdits.Clear();
                    Restore(next.Snapshot);
                }
                _pendingEdits.Clear();
            }

            if (frame > _cursor && NeedsRecompute(frame))
            {
                while (_cursor < frame) RecomputeNext(null);
            }
            else
            {
                StateSnapshot target = frame == _head ? _headState : Record(frame + 1)!.Snapshot;
                Restore(target);
                _cursor = frame;
                if (Record(frame) is { } record && record.Hash is not null && target.ProgramGeneration == _programGeneration) _lastHash = record.Hash;
                else _lastHash = null;
                if (frame == _head && _headPendingEdits is not null)
                {
                    _replaying++;
                    try { foreach (HostEdit edit in _headPendingEdits) edit.Apply(this); }
                    finally { _replaying--; }
                    _pendingEdits.AddRange(_headPendingEdits);
                    _headPendingEdits = null;
                }
            }
            Changed();
        }
        if (applySwap && _pendingSwap is not null && _cursor < _head) SwapBehindHead();
    }

    private bool NeedsRecompute(long frame)
    {
        for (long f = _cursor + 1; f <= frame; f++)
            if (Record(f) is not { } r || !IsCurrent(r)) return true;
        return frame == _head ? !_headStateValid : Record(frame + 1) is not { SnapshotValid: true };
    }

    /// <summary>Shows a recorded frame: the window draws it, and stepping continues from it. Pauses live play and playback.</summary>
    public bool Seek(long frame)
    {
        lock (Sync)
        {
            if (!_recording || frame < Oldest || frame > _head || _head < 0) return false;
            if (_mode is PlaybackMode.Live or PlaybackMode.Playback or PlaybackMode.Loop) _mode = PlaybackMode.Paused;
            _endOfRecording = false;
            MoveTo(frame);
            Changed();
        }
        NotifyControl();
        return true;
    }

    /// <summary>Seeks one frame back. Only while paused.</summary>
    public bool StepBack()
    {
        lock (Sync)
        {
            if (_mode != PlaybackMode.Paused || _cursor - 1 < Oldest) return false;
        }
        return Seek(_cursor - 1);
    }

    /// <summary>Jumps to the head and goes live, ending any loop.</summary>
    public void GoToHead()
    {
        lock (Sync)
        {
            ClearLoop();
            if (_recording && _cursor < _head) MoveTo(_head);
            _mode = PlaybackMode.Live;
            _endOfRecording = false;
            _pendingSteps = 0;
            Changed();
        }
        NotifyControl();
    }

    /// <summary>A watch that became true in live play: its name and the frame. Live play paused there.</summary>
    public sealed record WatchHit(string Name, long Frame);

    /// <summary>The last watch that paused live play (null: none yet).</summary>
    public WatchHit? LastWatchHit { get; private set; }

    private readonly Dictionary<string, bool> _watchWas = new(StringComparer.Ordinal);

    /// <summary>After a live frame: a [Watch] that became true pauses live play on that frame.</summary>
    private int _quiet;

    /// <summary>A recorded frame replayed with every helper call recorded (see <see cref="CallTrace"/>).</summary>
    public sealed record CallRecording(long Frame, IReadOnlyList<CallNode> Calls, bool Truncated, int CodeVersion);

    private CallRecording? _lastCalls;

    private bool IsView(string variable) => Analysis.Variables.TryGetValue(variable, out VariableDecl? v) && v.View;

    /// <summary>
    /// A [View]: SVG markup the program draws of its own state, for the editor. Views are not computed while the program runs
    /// (they would cost every frame and fill the history with pictures); this evaluates one against the state now, or against
    /// the recorded state at the end of <paramref name="frame"/>, and puts the present back. Null when there is no such view
    /// or the frame is not recorded.
    /// </summary>
    public string? EvaluateView(string name, long? frame = null)
    {
        lock (Sync)
        {
            DefinitionStep? step = _steps.OfType<DefinitionStep>().FirstOrDefault(s => s.Decl.Variable == name && s.Evaluate is not null);
            if (step is null) return State.Globals.TryGetValue(name, out StateStore.GlobalSlot? slot) ? slot.Cell.Committed as string : null;
            if (frame is not long f || f == _cursor) return Draw(step);
            StateSnapshot? snapshot = StateAt(f);
            if (snapshot is null) return null;
            StateSnapshot saved = Capture();
            FrameHash? savedHash = _lastHash;
            FrameReport? savedLast = LastFrame;
            _replaying++;
            _quiet++;
            try
            {
                Restore(snapshot);
                return Draw(step);
            }
            finally
            {
                Restore(saved);
                _lastHash = savedHash;
                LastFrame = savedLast;
                _replaying--;
                _quiet--;
            }
        }

        static string? Draw(DefinitionStep step)
        {
            try { return step.Evaluate!() as string; }
            catch (Exception ex)
            {
                if (ex is System.Reflection.TargetInvocationException { InnerException: { } inner }) ex = inner;
                return $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 400 40\"><text x=\"4\" y=\"24\" fill=\"#ef6461\" font-size=\"12\">{System.Security.SecurityElement.Escape(ex.GetType().Name + ": " + ex.Message)}</text></svg>";
            }
        }
    }

    /// <summary>
    /// Replays frame <paramref name="frame"/> from its recorded start state, host edits and input with every helper call recorded,
    /// then puts the present back exactly as it was. The replay runs the current code (after a hot reload, that is what you ask
    /// about). Null when the frame is not in the history. The last recording is kept, so asking again is free.
    /// </summary>
    public CallRecording? RecordCalls(long frame)
    {
        lock (Sync)
        {
            if (_lastCalls is { } last && last.Frame == frame && last.CodeVersion == CodeVersion && !(Record(frame)?.Stale ?? true)) return last;
            FrameRecord? record = Record(frame);
            if (record is null || !record.SnapshotValid || record.Snapshot is null) return null;
            StateSnapshot saved = Capture();
            FrameHash? savedHash = _lastHash;
            FrameReport? savedLast = LastFrame;
            _replaying++;
            _quiet++;
            try
            {
                Restore(record.Snapshot);
                foreach (HostEdit edit in record.HostEdits) edit.Apply(this);
                using CallRecorder recorder = CallTrace.Record();
                ExecuteFrame(record.Input, null);
                return _lastCalls = new CallRecording(frame, recorder.Calls.ToList(), recorder.Truncated, CodeVersion);
            }
            finally
            {
                Restore(saved);
                _lastHash = savedHash;
                LastFrame = savedLast;
                _replaying--;
                _quiet--;
            }
        }
    }

    private void CheckWatches(long frame)
    {
        foreach (VariableDecl v in Analysis.Variables.Values)
        {
            if (!v.Watch) continue;
            bool now = State.Globals.TryGetValue(v.Name, out StateStore.GlobalSlot? slot) && slot.Cell.Committed is true;
            bool was = _watchWas.GetValueOrDefault(v.Name);
            _watchWas[v.Name] = now;
            if (!now || was) continue;
            LastWatchHit = new WatchHit(v.Name, frame);
            _mode = PlaybackMode.Paused;
            Changed();
        }
    }

    public void Pause()
    {
        lock (Sync)
        {
            _mode = PlaybackMode.Paused;
            Changed();
        }
        NotifyControl();
    }

    /// <summary>Play: live at the head, playback behind it, or the loop when one is set.</summary>
    public void Resume()
    {
        lock (Sync)
        {
            _mode = _loop is not null ? PlaybackMode.Loop : _cursor < _head && _recording ? PlaybackMode.Playback : PlaybackMode.Live;
            _pendingSteps = 0;
            _endOfRecording = false;
            Changed();
        }
        NotifyControl();
    }

    /// <summary>
    /// One frame forward while paused. Behind the head the frame is recomputed from the tape right away (the window shows it
    /// on its next tick, however slowly a hidden window ticks); at the head the next host tick runs it with live input.
    /// Returns false if the program is not paused.
    /// </summary>
    public bool Step()
    {
        lock (Sync)
        {
            if (_mode != PlaybackMode.Paused) return false;
            if (_recording && _cursor < _head) RecomputeNext(null);
            else _pendingSteps++;
            Changed();
        }
        NotifyControl();
        return true;
    }

    /// <summary>Sets the time scale (one of <see cref="Speeds"/>). Returns false for any other value.</summary>
    public bool SetSpeed(float scale)
    {
        int index = Speeds.ToList().FindIndex(s => Math.Abs(s - scale) < 1e-4);
        if (index < 0) return false;
        lock (Sync)
        {
            float s = Speeds[index];
            _ticksPerFrame = s >= 1 ? 1 : (int)Math.Round(1 / s);
            _framesPerTick = s > 1 ? (int)Math.Round(s) : 1;
            _ticks = 0;
            Changed();
        }
        NotifyControl();
        return true;
    }

    /// <summary>
    /// A click into the game window: during playback (or paused behind the head) the tape is cut at the cursor and play goes
    /// live; during a loop, live input is recorded from the cursor to the loop's end; paused at the head, play goes live.
    /// </summary>
    public void TakeOver()
    {
        lock (Sync)
        {
            if (_loop is not null && _mode == PlaybackMode.Loop)
            {
                if (!_loop.Recording)
                {
                    if (_cursor >= _loop.To || _cursor < _loop.From - 1) RestartLoop();
                    _loop.Recording = true;
                    InvalidateAfter(_cursor);
                }
            }
            else if (_mode != PlaybackMode.Live)
            {
                ClearLoop();
                if (_recording && _cursor < _head) Cut();
                _mode = PlaybackMode.Live;
                _endOfRecording = false;
            }
            Changed();
        }
        NotifyControl();
    }

    // ------------------------------------------------------------------ loops

    /// <summary>
    /// Loops frames <paramref name="from"/>..<paramref name="to"/> (both recorded), or, with no range, the whole saved timeline
    /// (oldest to head). Starts playing the loop. Returns false if the range is not inside the history.
    /// </summary>
    public bool SetLoop(long? from = null, long? to = null)
    {
        lock (Sync)
        {
            if (!_recording || _head < 0) return false;
            long end = to ?? _head;
            long start = from ?? Oldest;
            if (start > end || start < Oldest || end > _head || Record(start) is null) return false;
            LoopState loop = new LoopState(start, end);
            for (long f = start; f <= end; f++) loop.Pinned[f] = Record(f)!;
            _loop = loop;
            _mode = PlaybackMode.Loop;
            _endOfRecording = false;
            RestartLoop(countIteration: false);
            Changed();
        }
        NotifyControl();
        return true;
    }

    public void LoopOff()
    {
        lock (Sync)
        {
            ClearLoop();
            if (_mode == PlaybackMode.Loop) _mode = PlaybackMode.Paused;
            Changed();
        }
        NotifyControl();
    }

    private void ClearLoop()
    {
        if (_loop is null) return;
        _loop = null;
        Changed();
    }

    /// <summary>Goes back to the loop's start; compares the pass that just ended with the one before it.</summary>
    private void RestartLoop(bool countIteration = true)
    {
        LoopState loop = _loop!;
        if (countIteration && loop.Current.Count > 0)
        {
            if (loop.Previous is { } previous)
            {
                loop.IterationDivergence = null;
                for (long f = loop.From; f <= loop.To; f++)
                {
                    if (!loop.Current.TryGetValue(f, out FrameHash? now) || !previous.TryGetValue(f, out FrameHash? before)) continue;
                    IReadOnlyList<string> differences = now.DifferencesFrom(before);
                    if (differences.Count == 0) continue;
                    loop.IterationDivergence = new Divergence(f, differences, now.OnlyOneSide(before));
                    break;
                }
            }
            loop.Previous = loop.Current;
            loop.Current = [];
            loop.Iteration++;
        }
        if (_pendingEdits.Count > 0 && _cursor < loop.To && Record(_cursor + 1) is { } next)
            next.HostEdits = [.. _pendingEdits, .. next.HostEdits]; // edits made during the pass stay on the loop's tape
        _pendingEdits.Clear();
        FrameRecord first = Record(loop.From)!;
        Restore(first.Snapshot);
        _cursor = loop.From - 1;
        _lastHash = Record(_cursor) is { Hash: { } h } && first.Snapshot.ProgramGeneration == _programGeneration ? h : null;
        Changed();
    }

    private FrameReport? AdvanceLoop(Func<InputState> input, IFrameRenderer? renderer)
    {
        LoopState loop = _loop!;
        if (_cursor >= loop.To || _cursor < loop.From - 1)
        {
            if (loop.Recording) loop.Recording = false; // the new recording is in place; the next pass plays it
            RestartLoop();
        }
        FrameReport report = RecomputeNext(renderer, loop.Recording ? input() : null);
        if (Record(report.Frame)?.Hash is { } hash) loop.Current[report.Frame] = hash;
        if (_cursor >= loop.To && loop.Recording) loop.Recording = false;
        return report;
    }

    // ------------------------------------------------------------------ the host's tick

    /// <summary>
    /// What a host calls once per tick. Live: runs a frame with <paramref name="input"/> (read only when a frame runs).
    /// Playback and loop: recompute the next frame from the tape. Paused: only pending steps run. On ticks that run no frame,
    /// it redraws the current one (the last committed Screen) and returns null. The time scale
    /// decides how many ticks a frame takes; <paramref name="scaled"/> false (headless) ignores it.
    /// </summary>
    public FrameReport? Advance(Func<InputState> input, IFrameRenderer? renderer = null, bool scaled = true)
    {
        try
        {
            lock (Sync)
            {
                if (_mode == PlaybackMode.Paused)
                {
                    if (_pendingSteps == 0)
                    {
                        Redraw(renderer);
                        return null;
                    }
                    _pendingSteps--;
                    Changed();
                    return _recording && _cursor < _head ? RecomputeNext(renderer) : RunLive(input(), renderer);
                }

                if (scaled && ++_ticks < _ticksPerFrame)
                {
                    Redraw(renderer);
                    return null;
                }
                _ticks = 0;

                switch (_mode)
                {
                    case PlaybackMode.Playback:
                        if (_cursor < _head)
                        {
                            for (int k = 1; k < _framesPerTick && _cursor + 1 < _head; k++) RecomputeNext(null);
                            return RecomputeNext(renderer);
                        }
                        _mode = PlaybackMode.Paused;
                        _endOfRecording = true;
                        Changed();
                        Redraw(renderer);
                        return null;
                    case PlaybackMode.Loop when _loop is not null:
                        return AdvanceLoop(input, renderer);
                    default:
                        _mode = PlaybackMode.Live;
                        // faster than real time: the extra frames run without drawing
                        for (int k = 1; k < _framesPerTick; k++) RunLive(input(), null);
                        return RunLive(input(), renderer);
                }
            }
        }
        finally
        {
            NotifyControl();
        }
    }

    private void Redraw(IFrameRenderer? renderer)
    {
        if (renderer is not null) Render(renderer);
    }

    // ------------------------------------------------------------------ host edits on the tape

    /// <summary>Called before a host edit changes state. Behind the head, the edit changes the past: what follows becomes stale.</summary>
    private void BeforeHostEdit()
    {
        if (_replaying > 0 || _editDepth > 0 || !_recording || _cursor >= _head) return;
        if (_pendingEdits.Count > 0) return; // already done for an earlier edit at this cursor
        FrameRecord next = Record(_cursor + 1)!;
        next.Snapshot = Capture(); // the state before the edits: they are applied on top of it when the frame is computed
        next.SnapshotValid = true;
        InvalidateAfter(_cursor);
    }

    private void RecordEdit(HostEdit edit)
    {
        if (_replaying > 0 || _editDepth > 0 || !_recording) return;
        _pendingEdits.Add(edit);
    }

    // ------------------------------------------------------------------ status

    /// <summary>The one-line status the window host draws over the game (H3), or null in live play at 1×.</summary>
    public string? StatusLine
    {
        get
        {
            lock (Sync)
            {
                string speed = SpeedLabel(_framesPerTick > 1 ? _framesPerTick : 1f / _ticksPerFrame);
                return _mode switch
                {
                    PlaybackMode.Live => _ticksPerFrame == 1 && _framesPerTick == 1 ? null : $"LIVE {speed}",
                    PlaybackMode.Paused => $"PAUSED · frame {_cursor}" + (_endOfRecording ? " · End of recording" : _loop is not null ? $" · loop {_loop.From}–{_loop.To}" : ""),
                    PlaybackMode.Playback => $"PLAYBACK {speed} · click to take control",
                    PlaybackMode.Loop when _loop is not null => $"LOOP {_loop.From}–{_loop.To} · iteration {_loop.Iteration}" +
                        (_loop.Recording ? " · recording" : " · click to re-record") + (_ticksPerFrame == 1 && _framesPerTick == 1 ? "" : $" · {speed}"),
                    _ => null,
                };
            }
        }
    }

    public static string SpeedLabel(float speed) => speed switch
    {
        >= 1.5f => $"{speed:0}×",
        >= 0.99f => "1×",
        >= 0.49f => "½×",
        >= 0.24f => "¼×",
        _ => "⅒×",
    };

    /// <summary>The history for the editor: range, cursor, mode, loop, cut, divergence and every recorded frame.</summary>
    public HistoryInfo History()
    {
        lock (Sync)
        {
            List<HistoryFrame> frames = Records().Select(r => new HistoryFrame(r.Frame, r.Trace?.DurationMs ?? 0, r.CodeVersion,
                r.Stale || (r.Frame > _cursor && r.CodeVersion != CodeVersion), r.Diverged is { Count: > 0 })).ToList();
            return new HistoryInfo(Oldest, _head, _cursor, _mode, _framesPerTick > 1 ? _framesPerTick : 1f / _ticksPerFrame, _loop?.Info, _cut, _divergence,
                _endOfRecording, CodeVersion, frames);
        }
    }

    public LoopInfo? Loop
    {
        get { lock (Sync) return _loop?.Info; }
    }

    /// <summary>Where the timeline recomputed after the last change first differs from the old one, if it does.</summary>
    public Divergence? Divergence
    {
        get { lock (Sync) return _divergence; }
    }

    public bool EndOfRecording
    {
        get { lock (Sync) return _endOfRecording; }
    }
}
