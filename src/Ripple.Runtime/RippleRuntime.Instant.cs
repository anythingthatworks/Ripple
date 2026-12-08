using System.Diagnostics;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Runtime;

/// <summary>
/// One instant (TRIGGERS_SPEC 2, 5, 6): the world writes its inputs and delivers what the last instant left pending, the
/// schedule runs each function once per happening (on set) or once if a trigger changed (on change), every write is
/// recorded as a happening and as a contribution, written variables settle (the last set, or the start value, plus every
/// add) and commit, the world draws <c>Screen</c>, and spawns, destroys and deferred triggers are applied for the next one.
/// The runtime is the <see cref="IWriteSink"/> of every variable cell.
/// </summary>
public sealed partial class RippleRuntime : IWriteSink
{
    /// <summary>A variable, or one entity's entry of a component.</summary>
    private readonly record struct WriteKey(string Variable, int? Entity);

    /// <summary>One invocation's effect on a variable: its final value (a set), or what it added.</summary>
    private sealed record Contrib(string Function, int Invocation, bool Add, object? Value, Func<object?, object?>? Apply);

    /// <summary>Everything written to one variable (or entry) this instant.</summary>
    private sealed class WriteState(IVariable target, object? start)
    {
        private bool _hasSettled;
        private object? _settled;

        public IVariable Target { get; } = target;
        public object? Start { get; } = start;
        public List<Contrib> Contributions { get; } = [];

        public void Add(Contrib c)
        {
            Contributions.Add(c);
            _hasSettled = false;
        }

        /// <summary>The last set (or the start value), plus every add, in schedule order (TRIGGERS_SPEC 6).</summary>
        public object? Settled
        {
            get
            {
                if (_hasSettled) return _settled;
                object? value = Start;
                foreach (Contrib c in Contributions)
                    if (!c.Add) value = c.Value;
                foreach (Contrib c in Contributions)
                    if (c.Add) value = c.Apply!(value);
                _settled = value;
                _hasSettled = true;
                return value;
            }
        }

        public int Setters => Contributions.Where(c => !c.Add).Select(c => c.Function).Distinct().Count();
    }

    /// <summary>The running invocation's writes to one variable, folded into one contribution when it ends.</summary>
    private sealed class OpenWrite(IVariable target)
    {
        public IVariable Target { get; } = target;
        public bool Set;
        public object? Value;
        public Func<object?, object?>? Apply;
    }

    private sealed class RunStats(int order)
    {
        public int Order { get; } = order;
        public double DurationMs;
        public int Invocations;
        public int? Entities;
    }

    /// <summary>What the next instant delivers before anything runs (part of the state: snapshots keep it).</summary>
    private List<PendingTrigger> _pending = [];

    // ---- per instant
    private readonly Dictionary<WriteKey, WriteState> _writes = new();
    private readonly List<Happening> _happenings = [];
    private readonly Dictionary<string, List<Happening>> _happeningsOf = new(StringComparer.Ordinal);
    private readonly Dictionary<WriteKey, object?> _forced = new();
    private readonly Dictionary<string, List<PendingTrigger>> _deferredFor = new(StringComparer.Ordinal);
    private readonly Dictionary<string, (object? Old, object? New)> _inputs = new(StringComparer.Ordinal);
    private readonly List<int> _depths = [];
    private readonly Dictionary<WriteKey, OpenWrite> _open = new();
    private readonly Dictionary<string, RunStats> _runs = new(StringComparer.Ordinal);
    private List<InvocationTrace>? _invocationTraces;
    private string? _writer;
    private int _invocation = -1;
    private int _startHappenings;

    /// <summary>Variables written, changed or delivered this instant: definitions that read one are recomputed.</summary>
    private readonly HashSet<string> _dirty = new(StringComparer.Ordinal);

    /// <summary>The keys written this instant, by variable (for enumerating a table's settled entries).</summary>
    private readonly Dictionary<string, List<WriteKey>> _writtenKeys = new(StringComparer.Ordinal);

    /// <summary>Definitions recomputed this instant, in order (for the trace).</summary>
    private readonly List<string> _recomputed = [];

    /// <summary>True while a definition is evaluated: reads see settled values (REACTIONS_SPEC 3.2).</summary>
    private bool _readSettled;

    /// <summary>The writer of a definition's value in traces.</summary>
    public const string DefinitionWriter = "$definition";

    /// <summary>Variables whose settled value something cares about (an on-change trigger or a read), plus the outputs.</summary>
    private HashSet<string> _settledUsed = new(StringComparer.Ordinal);

    /// <summary>Input variables some function triggers on: only their writes are recorded as happenings.</summary>
    private HashSet<string> _triggeredInputs = new(StringComparer.Ordinal);

    private const string World = "$world", Init = "$init", Spawned = "$spawn", Host = "$host", Structure = "$structure";

    private void PrepareSchedule(ProgramAnalysis analysis)
    {
        _settledUsed = new HashSet<string>(BuiltinNames.Outputs.Keys, StringComparer.Ordinal);
        foreach (DefinitionDecl d in analysis.Definitions.Values) _settledUsed.UnionWith(d.Reads);
        foreach (ListenerDecl f in analysis.Listeners.Values)
        {
            _settledUsed.UnionWith(f.Reads);
            foreach (TriggerDecl t in f.Triggers)
                if (t.Mode == TriggerMode.OnChange) _settledUsed.Add(t.Variable);
        }
        _triggeredInputs = analysis.Listeners.Values.SelectMany(f => f.Triggers).Select(t => t.Variable)
            .Where(BuiltinNames.Inputs.ContainsKey).ToHashSet(StringComparer.Ordinal);
    }

    // ------------------------------------------------------------------ the instant

    private (FrameReport Report, FrameHash? Hash) ExecuteFrame(InputState input, IFrameRenderer? renderer)
    {
        long frameStart = Stopwatch.GetTimestamp();
        ApplyPendingSwap();
        BeginInstant();

        // 1. Start: the world writes its inputs, then what the last instant left pending is delivered.
        WriteInputs(input);
        List<PendingTrigger> delivered = _pending;
        _pending = [];
        foreach (PendingTrigger p in delivered) Deliver(p);
        _startHappenings = _happenings.Count;

        // 2. Run: reactions, and definitions as what they read settles (REACTIONS_SPEC 5).
        foreach (object step in _steps)
        {
            if (step is Scheduled s) RunFunction(s);
            else RunDefinition((DefinitionStep)step);
        }

        // 3–4. Settle and commit.
        HashSet<string> changed = new HashSet<string>(StringComparer.Ordinal);
        // Host edits and new globals changed state before this instant: their hashes must be taken again.
        foreach (PendingTrigger p in delivered)
            if (p.OnlyFunction is null && p.Writer is Host or Init) changed.Add(p.Variable);
        // Inputs the world changed, and what came into existence, changed too (for live pulses on their on-change edges).
        foreach ((string? name, (object? old, object? value)) in _inputs)
            if (!Equals(old, value)) changed.Add(name);
        foreach (WriteKey key in _forced.Keys) changed.Add(key.Variable);
        List<SettledValue>? settled = Tracing ? new List<SettledValue>() : null;
        List<string> conflicts = new List<string>();
        List<PendingTrigger> next = new List<PendingTrigger>();
        QueueDeferred(next);
        Commit(changed, settled, conflicts);

        // 5. Output.
        double renderMs = 0, presentMs = 0;
        if (renderer is not null)
        {
            long renderStart = Stopwatch.GetTimestamp();
            presentMs = Render(renderer);
            renderMs = Stopwatch.GetElapsedTime(renderStart).TotalMilliseconds - presentMs;
        }

        // 6. Structure.
        long endStart = Stopwatch.GetTimestamp();
        IReadOnlyList<StateStore.Spawned> spawned = State.ApplyStructuralChanges();
        foreach (StateStore.Spawned s in spawned)
        {
            next.Add(new PendingTrigger(s.Component, s.Entity, null, s.Value, Spawned, Write: true, Change: true));
            changed.Add(s.Component);
            if (FrameCount > Changes.Head) Changes.Add(s.Component, new Change(FrameCount, s.Entity, s.Value, "spawn"));
        }
        UpdateDefinitionDomains(next, changed, spawned.Select(s => s.Component).Concat(State.LastMembershipChanged));
        // Tables that lost entries: what reads them (a count, a loop) is recomputed next instant.
        foreach (string name in State.LastMembershipChanged)
            next.Add(new PendingTrigger(name, null, null, null, Structure, Write: false, Change: false));
        if (State.LastSpawned > 0 || State.LastDestroyed > 0)
        {
            changed.Add(BuiltinNames.Entities);
            if (State.LastDestroyed > 0) changed.UnionWith(State.Tables.Keys);
        }
        _pending.AddRange(next);

        FrameHash? hash = Recording ? _hasher.Hash(State, changed, _lastHash) : null;
        _lastHash = hash;

        List<string> ran = _schedule.Where(s => _runs.ContainsKey(s.Decl.Name)).Select(s => s.Decl.Name).ToList();
        FrameTrace? trace = null;
        if (Tracing)
        {
            Dictionary<string, IReadOnlyDictionary<string, long>> writes = _happenings.Where(h => h.Invocation is not null)
                .GroupBy(h => h.Writer)
                .ToDictionary(g => g.Key, g => (IReadOnlyDictionary<string, long>)g.GroupBy(h => h.Variable, StringComparer.Ordinal)
                    .ToDictionary(v => v.Key, v => (long)v.Count(), StringComparer.Ordinal), StringComparer.Ordinal);
            List<ListenerRun> runs = ran.Select(name =>
            {
                RunStats r = _runs[name];
                return new ListenerRun(name, r.Order, r.DurationMs, r.Entities,
                    writes.TryGetValue(name, out IReadOnlyDictionary<string, long>? w) ? w : new Dictionary<string, long>(), r.Invocations);
            }).ToList();
            EndOfFrameTrace end = new EndOfFrameTrace(State.LastSpawned, State.LastDestroyed, Stopwatch.GetElapsedTime(endStart).TotalMilliseconds);
            trace = new FrameTrace(FrameCount, Stopwatch.GetElapsedTime(frameStart).TotalMilliseconds - presentMs, runs, renderMs, end,
                changed.Order(StringComparer.Ordinal).ToList())
            {
                Happenings = _happenings.ToList(),
                Invocations = _invocationTraces!,
                Settled = settled!,
                Conflicts = conflicts,
                Delivered = delivered,
                Definitions = _recomputed.ToList(),
            };
        }

        Changes.EndFrame(FrameCount);
        FrameReport report = new FrameReport(FrameCount, ran, changed, trace);
        FrameCount++;
        LastFrame = report;
        if (_quiet == 0) FrameCompleted?.Invoke(report);
        return (report, hash);
    }

    private void BeginInstant()
    {
        _writes.Clear();
        _happenings.Clear();
        _happeningsOf.Clear();
        _forced.Clear();
        _deferredFor.Clear();
        _depths.Clear();
        _open.Clear();
        _runs.Clear();
        _invocationTraces = Tracing ? [] : null;
        _writer = null;
        _invocation = -1;
        _dirty.Clear();
        _writtenKeys.Clear();
        _recomputed.Clear();
        _definitionDepth.Clear();
        _readSettled = false;
    }

    /// <summary>The world's writes (TRIGGERS_SPEC 4): time and keys every instant; the rest in the first instant.</summary>
    private void WriteInputs(InputState input)
    {
        bool first = !Started;
        _inputs.Clear();
        float oldTime = Time;
        float oldDelta = DeltaTime;
        DeltaTime = Options.DeltaTime;
        Time += DeltaTime;
        WriteInput("Time", oldTime, Time);
        WriteInput("DeltaTime", oldDelta, DeltaTime);
        WriteInput("FrameCount", first ? 0L : FrameCount - 1, FrameCount);
        foreach (Key key in Enum.GetValues<Key>())
        {
            if (key == Key.None) continue;
            WriteInput("Key" + key, Keys.Down(key), input.Down(key));
        }
        Keys = input;

        if (first)
        {
            Started = true;
            WriteInput("Started", false, true);
            WriteInput("ScreenWidth", 0, ScreenWidth);
            WriteInput("ScreenHeight", 0, ScreenHeight);
            WriteInput("RunSeed", 0L, RunSeed);
            // Every global's initializer counts as a write and a change, and every definition as a change (3.4).
            foreach ((string? name, StateStore.GlobalSlot? slot) in State.Globals)
            {
                if (!Analysis.Definitions.ContainsKey(name)) AddHappening(new Happening(_happenings.Count, Init, name, null, null, slot.Cell.Committed));
                _forced.TryAdd(new WriteKey(name, null), null);
                _dirty.Add(name);
            }
            foreach (DefinitionDecl? d in Analysis.Definitions.Values.Where(d => !d.PerEntity))
            {
                _forced.TryAdd(new WriteKey(d.Variable, null), null);
                _dirty.Add(d.Variable);
            }
        }
        else
        {
            _inputs["Started"] = (true, true);
            _inputs["ScreenWidth"] = (ScreenWidth, ScreenWidth);
            _inputs["ScreenHeight"] = (ScreenHeight, ScreenHeight);
            _inputs["RunSeed"] = (RunSeed, RunSeed);
        }
    }

    private void WriteInput(string name, object? old, object? value)
    {
        _inputs[name] = (old, value);
        if (!Equals(old, value)) _dirty.Add(name);
        if (_triggeredInputs.Contains(name)) AddHappening(new Happening(_happenings.Count, World, name, null, old, value));
    }

    private void Deliver(PendingTrigger p)
    {
        if (p.OnlyFunction is { } only)
        {
            if (!_deferredFor.TryGetValue(only, out List<PendingTrigger>? list)) _deferredFor[only] = list = [];
            list.Add(p);
            return;
        }
        _dirty.Add(p.Variable);
        if (p.Writer == Structure) return; // only marks what reads the table for recomputing
        if (p.Write) AddHappening(new Happening(_happenings.Count, p.Writer, p.Variable, p.Entity, p.Old, p.New));
        if (p.Change) _forced.TryAdd(new WriteKey(p.Variable, p.Entity), p.Old);
    }

    private void AddHappening(Happening h)
    {
        _happenings.Add(h);
        if (!_happeningsOf.TryGetValue(h.Variable, out List<Happening>? list)) _happeningsOf[h.Variable] = list = [];
        list.Add(h);
    }

    // ------------------------------------------------------------------ running functions (5.2)

    private void RunFunction(Scheduled s)
    {
        ListenerDecl f = s.Decl;
        if (f.Mode == TriggerMode.OnSet) RunOnSet(s, f.Triggers[0]);
        else if (f.HasComponentTrigger) RunOnComponentChange(s);
        else RunOnChange(s);
    }

    /// <summary>Once per happening of the trigger variable, in happening order.</summary>
    private void RunOnSet(Scheduled s, TriggerDecl t)
    {
        List<Happening> happenings = _happeningsOf.TryGetValue(t.Variable, out List<Happening>? all) ? all : [];
        if (t.Deferred)
        {
            // A Next trigger carries the last instant's writes, the world's and deliveries' included (REACTIONS_SPEC 6.2).
            if (_deferredFor.TryGetValue(s.Decl.Name, out List<PendingTrigger>? queued))
                foreach (PendingTrigger p in queued)
                    if (p.Write && p.Variable == t.Variable && Exists(t, p.Entity))
                        Invoke(s, new Invocation([p.Old], [p.New], p.Entity), "deferred set", [t.Variable], p.Entity, null, 1);
            return;
        }
        // Writes made by functions that run later belong to a deferred edge; on a scheduled edge they cannot happen.
        int count = happenings.Count;
        for (int i = 0; i < count; i++)
        {
            Happening h = happenings[i];
            if (!Exists(t, h.Entity)) continue;
            Invoke(s, new Invocation([h.Old], [h.New], h.Entity), "set", [t.Variable], h.Entity, h.Index, DepthOf(h) + 1);
        }
    }

    /// <summary>How a change invoked a reaction, for the trace: this instant, or delivered from the last one by <c>Next</c>.</summary>
    private static string ChangeKind(Scheduled s) => s.Decl.Triggers.Any(t => t.Deferred) ? "deferred change" : "change";

    /// <summary>Once if any trigger's settled value differs from its start value.</summary>
    private void RunOnChange(Scheduled s)
    {
        IReadOnlyList<TriggerDecl> triggers = s.Decl.Triggers;
        object?[] old = new object?[triggers.Count];
        object?[] @new = new object?[triggers.Count];
        List<string> changed = new List<string>();
        int depth = 0;
        for (int i = 0; i < triggers.Count; i++)
        {
            TriggerDecl t = triggers[i];
            (object? start, object? settled, bool isChanged, int d) = Probe(s.Decl.Name, t, null);
            old[i] = start;
            @new[i] = settled;
            if (!isChanged) continue;
            if (t.Form == TriggerForm.Rising && settled is not true) continue; // only the edge to true
            changed.Add(t.Variable);
            depth = Math.Max(depth, d);
        }
        if (changed.Count > 0) Invoke(s, new Invocation(old, @new, null), ChangeKind(s), changed, null, null, depth + 1);
    }

    /// <summary>Once per entity whose entry changed, in entity order.</summary>
    private void RunOnComponentChange(Scheduled s)
    {
        IReadOnlyList<TriggerDecl> triggers = s.Decl.Triggers;
        SortedSet<int> entities = new SortedSet<int>();
        foreach (TriggerDecl t in triggers)
        {
            foreach (WriteKey key in _writes.Keys)
                if (key.Variable == t.Variable && key.Entity is int e) entities.Add(e);
            foreach (WriteKey key in _forced.Keys)
                if (key.Variable == t.Variable && key.Entity is int e) entities.Add(e);
            if (t.Deferred && _deferredFor.TryGetValue(s.Decl.Name, out List<PendingTrigger>? queued))
                foreach (PendingTrigger p in queued)
                    if (p.Change && p.Variable == t.Variable && p.Entity is int e) entities.Add(e);
        }
        foreach (int e in entities)
        {
            object?[] old = new object?[triggers.Count];
            object?[] @new = new object?[triggers.Count];
            List<string> changed = new List<string>();
            int depth = 0;
            bool exists = true;
            for (int i = 0; i < triggers.Count; i++)
            {
                TriggerDecl t = triggers[i];
                exists &= Exists(t, e);
                (object? start, object? settled, bool isChanged, int d) = Probe(s.Decl.Name, t, e);
                old[i] = start;
                @new[i] = settled;
                if (!isChanged) continue;
                if (t.Form == TriggerForm.Rising && settled is not true) continue;
                changed.Add(t.Variable);
                depth = Math.Max(depth, d);
            }
            if (exists && changed.Count > 0) Invoke(s, new Invocation(old, @new, e), ChangeKind(s), changed, e, null, depth + 1);
        }
    }

    /// <summary>
    /// A trigger's start and settled value this instant, whether it changed, and the deepest invocation that wrote it. On a
    /// deferred edge, the change is the one the last instant committed.
    /// </summary>
    private (object? Start, object? Settled, bool Changed, int Depth) Probe(string function, TriggerDecl t, int? entity)
    {
        WriteKey key = new WriteKey(t.Variable, entity);
        bool forced = _forced.TryGetValue(key, out object? forcedOld);
        if (_inputs.TryGetValue(t.Variable, out (object? Old, object? New) input))
            return (forced ? forcedOld : input.Old, input.New, forced || !Equals(input.Old, input.New), 0);

        if (t.Deferred)
        {
            object? current = CommittedValue(t.Variable, entity);
            if (_deferredFor.TryGetValue(function, out List<PendingTrigger>? queued))
                foreach (PendingTrigger p in queued)
                    if (p.Change && p.Variable == t.Variable && p.Entity == entity)
                        return (p.Old, current, true, 0);
            return (current, current, false, 0);
        }

        if (_writes.TryGetValue(key, out WriteState? w))
        {
            object? settled = w.Settled;
            object? start = forced ? forcedOld : w.Start;
            int depth = DepthOf(w, t.Variable);
            return (start, settled, forced || !Equals(w.Start, settled), depth);
        }
        object? value = CommittedValue(t.Variable, entity);
        return (forced ? forcedOld : value, value, forced, 0);
    }

    private bool Exists(TriggerDecl t, int? entity) => entity is not int id || !t.IsComponent || Entities.IsLive(id);

    private int DepthOf(Happening h) => h.Invocation is int i ? _depths[i] : 0;

    private void Invoke(Scheduled s, Invocation invocation, string trigger, IReadOnlyList<string> variables, int? entity, int? happening, int depth)
    {
        ListenerDecl f = s.Decl;
        int index = _depths.Count;
        _depths.Add(depth);
        _invocationTraces?.Add(new InvocationTrace(index, f.Name, s.Order, trigger, variables, entity, happening, depth));
        if (!_runs.TryGetValue(f.Name, out RunStats? stats)) _runs[f.Name] = stats = new RunStats(s.Order);
        stats.Invocations++;

        _writer = f.Name;
        _invocation = index;
        if (CallTrace.On) CallTrace.Invocation($"{f.Name}#{index}");
        _instance.__EntitiesProcessed = 0;
        long start = Stopwatch.GetTimestamp();
        try
        {
            s.Run(invocation);
        }
        catch (Exception ex) when (!Options.ThrowOnListenerError)
        {
            if (_failedListeners.Add(f.Name))
            {
                if (ex is System.Reflection.TargetInvocationException { InnerException: { } inner }) ex = inner;
                string? frame = ex.StackTrace?.Split('\n').FirstOrDefault(l => l.Contains(f.Fragment + ".cs"))?.Trim();
                _runtimeDiagnostics.Add(new RippleDiagnostic(Severity.Error, Codes.RuntimeError,
                    $"{ex.GetType().Name} in '{f.Name}' on frame {FrameCount}: {ex.Message}{(frame is null ? "" : $" ({frame})")}",
                    f.Fragment));
            }
        }
        finally
        {
            stats.DurationMs += Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            if (f.Params.Count > 0) stats.Entities = (stats.Entities ?? 0) + _instance.__EntitiesProcessed;
            CloseInvocation(f.Name, index);
            _writer = null;
            _invocation = -1;
        }
    }

    /// <summary>Turns the invocation's writes into contributions and forgets its own values.</summary>
    private void CloseInvocation(string function, int index)
    {
        foreach ((WriteKey key, OpenWrite? open) in _open)
        {
            _writes[key].Add(new Contrib(function, index, !open.Set, open.Value, open.Set ? null : open.Apply));
            switch (open.Target)
            {
                case IGlobal g: g.ClearOwn(); break;
                case ComponentTable t: t.ClearOwn(); break;
            }
        }
        _open.Clear();
    }

    // ------------------------------------------------------------------ IWriteSink (6)

    void IWriteSink.Set(IVariable variable, int? entity, object? old, object? value) => Write(variable, entity, old, value, null);

    void IWriteSink.Add(IVariable variable, int? entity, object? old, object? value, Func<object?, object?> apply) =>
        Write(variable, entity, old, value, apply);

    private void Write(IVariable variable, int? entity, object? old, object? value, Func<object?, object?>? apply)
    {
        if (_writer is null)
        {
            // Outside any function (a host or test writing through a cell): the value is committed directly.
            switch (variable)
            {
                case IGlobal g: g.Committed = value; g.ClearOwn(); break;
                case ComponentTable t when entity is int id: t.SetLiveDirect(id, value); t.ClearOwn(); break;
            }
            return;
        }

        WriteKey key = new WriteKey(variable.Name, entity);
        if (!_writes.ContainsKey(key)) NewWrite(key, variable);
        _dirty.Add(variable.Name);
        AddHappening(new Happening(_happenings.Count, _writer, variable.Name, entity, old, value, _invocation));
        if (!_open.TryGetValue(key, out OpenWrite? open)) _open[key] = open = new OpenWrite(variable);
        if (apply is null) open.Set = true;
        else if (!open.Set)
        {
            Func<object?, object?>? before = open.Apply;
            open.Apply = before is null ? apply : v => apply(before(v));
        }
        open.Value = value;
    }

    private static object? CommittedValue(IVariable variable, int? entity) => variable switch
    {
        IGlobal g => g.Committed,
        ComponentTable t when entity is int id => t.Live.TryGetValue(id, out object? v) ? v : null,
        _ => null,
    };

    private object? CommittedValue(string variable, int? entity)
    {
        if (State.Globals.TryGetValue(variable, out StateStore.GlobalSlot? g)) return g.Cell.Committed;
        if (State.Tables.TryGetValue(variable, out StateStore.TableSlot? t)) return entity is int id && t.Table.Live.TryGetValue(id, out object? v) ? v : null;
        if (variable == BuiltinNames.Screen) return Screen.Committed;
        return InputValue(variable);
    }

    /// <summary>An input variable's current value, or null if there is no such input.</summary>
    public object? InputValue(string name) => name switch
    {
        "Time" => Time,
        "DeltaTime" => DeltaTime,
        "FrameCount" => FrameCount,
        "ScreenWidth" => ScreenWidth,
        "ScreenHeight" => ScreenHeight,
        "RunSeed" => RunSeed,
        "Started" => Started,
        _ when name.StartsWith("Key", StringComparison.Ordinal) && Enum.TryParse<Key>(name[3..], out Key key) && key != Key.None => Keys.Down(key),
        _ => null,
    };

    // ------------------------------------------------------------------ settle, commit, defer

    /// <summary>Deferred edges (5.3) carry this instant's writes and changes to the next one.</summary>
    private void QueueDeferred(List<PendingTrigger> next)
    {
        foreach (Scheduled s in _schedule)
        foreach (TriggerDecl t in s.Decl.Triggers)
        {
            if (!t.Deferred) continue;
            if (t.Mode == TriggerMode.OnSet)
            {
                if (!_happeningsOf.TryGetValue(t.Variable, out List<Happening>? happenings)) continue;
                foreach (Happening h in happenings)
                    next.Add(new PendingTrigger(t.Variable, h.Entity, h.Old, h.New, h.Writer, Write: true, Change: false, s.Decl.Name));
            }
            else
            {
                foreach (WriteKey key in _writtenKeys.GetValueOrDefault(t.Variable) ?? [])
                {
                        WriteState w = _writes[key];
                        object? settled = w.Settled;
                    if (!Equals(w.Start, settled) || _forced.ContainsKey(key))
                        next.Add(new PendingTrigger(t.Variable, key.Entity, _forced.TryGetValue(key, out object? forcedOld) ? forcedOld : w.Start, settled, "$deferred", Write: false, Change: true, s.Decl.Name));
                }
                // What came into existence changed too (3.4), even where no definition or reaction wrote it this instant.
                foreach ((WriteKey key, object? old) in _forced)
                    if (key.Variable == t.Variable && !_writes.ContainsKey(key))
                        next.Add(new PendingTrigger(t.Variable, key.Entity, old, CommittedValue(t.Variable, key.Entity), "$deferred", Write: false, Change: true, s.Decl.Name));
            }
        }
    }

    private void Commit(HashSet<string> changed, List<SettledValue>? settled, List<string> conflicts)
    {
        Dictionary<ComponentTable, List<KeyValuePair<int, object?>>>? tables = null;
        foreach ((WriteKey key, WriteState? w) in _writes)
        {
            object? value = w.Settled;
            bool isChanged = !Equals(w.Start, value);
            bool conflict = w.Setters >= 2 && _settledUsed.Contains(key.Variable);
            if (conflict)
            {
                string label = key.Entity is int e ? $"{key.Variable}[{e}]" : key.Variable;
                conflicts.Add(label);
                if (_reportedConflicts.Add(key.Variable))
                {
                    string setters = string.Join(", ", w.Contributions.Where(c => !c.Add).Select(c => c.Function).Distinct());
                    _runtimeDiagnostics.Add(new RippleDiagnostic(Severity.Warning, Codes.SetConflictAtRuntime,
                        $"Set conflict on '{label}' in frame {FrameCount}: {setters} all set it, and the last one in schedule order won."));
                }
            }
            if (isChanged) changed.Add(key.Variable);
            if (isChanged && FrameCount > Changes.Head)
                Changes.Add(key.Variable, new Change(FrameCount, key.Entity, value, string.Join(", ", w.Contributions.Select(c => c.Function).Distinct())));
            settled?.Add(new SettledValue(key.Variable, key.Entity, w.Start, value,
                w.Contributions.Select(c => new Contribution(c.Function, c.Invocation, c.Add ? "add" : c.Function == DefinitionWriter ? "define" : "set", c.Value)).ToList(), isChanged, conflict));
            switch (w.Target)
            {
                case IGlobal g:
                    g.Committed = value;
                    break;
                case ComponentTable t when isChanged && key.Entity is int id:
                    tables ??= [];
                    if (!tables.TryGetValue(t, out List<KeyValuePair<int, object?>>? list)) tables[t] = list = [];
                    list.Add(KeyValuePair.Create(id, value));
                    break;
            }
        }
        if (tables is not null)
            foreach ((ComponentTable? table, List<KeyValuePair<int, object?>>? entries) in tables) table.Commit(entries);
    }
}
