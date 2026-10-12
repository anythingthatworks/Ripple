using System.Collections.Immutable;
using System.Diagnostics;
using Ripple.Builtins;
using Ripple.Compiler;
using Ripple.Core;

namespace Ripple.Runtime;

/// <summary>One entity whose component value a listener changed.</summary>
/// <param name="Existed">The entity had a value before (false: newly set, e.g. on a spawned entity).</param>
/// <param name="Exists">The entity has a value after (false: removed).</param>
public sealed record EntityChange(int Entity, object? Before, object? After, bool Existed, bool Exists);

/// <summary>What one listener run did to one variable it writes (HISTORY_SPEC H5).</summary>
/// <param name="Kind">"global", "component", "event" or "entities".</param>
/// <param name="Changes">Components: the changed entities (at most <see cref="FrameObserver.MaxEntries"/>).</param>
/// <param name="MoreChanges">Changed entities beyond the ones listed.</param>
/// <param name="Emitted">Events: the payloads emitted by this run.</param>
/// <param name="Spawned">Entities: ids spawned by this run.</param>
/// <param name="Destroyed">Entities: ids this run marked for destruction.</param>
public sealed record VariableWrite(
    string Variable, string Kind, object? Before, object? After,
    IReadOnlyList<EntityChange> Changes, int MoreChanges,
    IReadOnlyList<object?> Emitted, int MoreEmitted,
    IReadOnlyList<int> Spawned, IReadOnlyList<int> Destroyed)
{
    public bool Changed => Kind switch
    {
        "global" => !Equals(Before, After),
        "component" => Changes.Count > 0,
        "event" => Emitted.Count > 0,
        _ => Spawned.Count > 0 || Destroyed.Count > 0,
    };
}

/// <summary>Deep mode: one component write, tagged with its entity and where in the source it happened.</summary>
public sealed record ComponentWrite(string Component, int Entity, object? Before, object? After, bool Existed, SourceLocation? Location);

/// <summary>Deep mode: the first read of one entity's component value by a listener run.</summary>
public sealed record ComponentRead(string Component, int Entity, object? Value, bool Previous);

/// <summary>One listener run seen by a sandbox replay, with real values (HISTORY_SPEC H5).</summary>
/// <param name="Reads">Each variable it reads, at the moment it started: a global's value, a table's live map, an event's payloads.</param>
/// <param name="PreviousReads">The same for its <c>Previous(X)</c> reads.</param>
/// <param name="Entities">Per-entity listeners: the entities it processed.</param>
public sealed record ListenerObservation(
    string Listener, int Order, bool PerEntity,
    IReadOnlyDictionary<string, object?> Reads,
    IReadOnlyDictionary<string, object?> PreviousReads,
    IReadOnlyList<VariableWrite> Writes,
    IReadOnlyList<int>? Entities,
    IReadOnlyList<ComponentWrite> ComponentWrites,
    IReadOnlyList<ComponentRead> ComponentReads,
    IReadOnlySet<string> Enumerated);

/// <summary>A frame replayed in a sandbox: every listener run with values, the frame's events, and its tape.</summary>
public sealed record SandboxReplay(
    long Frame, int CodeVersion, bool Deep,
    IReadOnlyList<ListenerObservation> Listeners,
    IReadOnlyDictionary<string, IReadOnlyList<object?>> Payloads,
    IReadOnlyDictionary<string, int> EventCounts,
    IReadOnlyList<HostEdit> HostEdits,
    InputState Input,
    double DurationMs);

/// <summary>
/// Watches the listener runs of a sandbox frame: values read at the start, before and after values of what it writes,
/// the entities it processed and, in deep mode, every component read and write with the entity and source line.
/// </summary>
internal sealed class FrameObserver(RippleRuntime runtime, bool deep) : IListenerObserver, IComponentObserver
{
    /// <summary>Most entities (or event payloads) listed per write; the rest are counted.</summary>
    public const int MaxEntries = 64;

    public List<ListenerObservation> Listeners { get; } = [];

    private ListenerDecl? _current;
    private Dictionary<string, object?> _reads = [];
    private Dictionary<string, object?> _previousReads = [];
    private readonly Dictionary<string, object?> _before = new(StringComparer.Ordinal);
    private List<int>? _entities;
    private List<ComponentWrite> _componentWrites = [];
    private List<ComponentRead> _componentReads = [];
    private HashSet<(string, int, bool)> _readKeys = [];
    private HashSet<string> _enumerated = [];
    private readonly Dictionary<string, string[]> _sourceLines = new(StringComparer.Ordinal);

    private StateStore State => runtime.State;

    public void BeforeListener(ListenerDecl listener, int order)
    {
        _current = listener;
        _reads = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var name in listener.Reads) _reads[name] = Value(name);
        _previousReads = new Dictionary<string, object?>(StringComparer.Ordinal);
        foreach (var name in listener.PreviousReads) _previousReads[name] = PreviousValue(name);
        _entities = listener.Kind == ListenerKind.PerEntity
            ? State.Query(listener.Params.Select(p => State.Tables[p.Component].Table).ToArray()).Select(e => e.Id).ToList()
            : null;
        _before.Clear();
        foreach (var name in listener.Writes) _before[name] = WriteState(name);
        _componentWrites = [];
        _componentReads = [];
        _readKeys = [];
        _enumerated = [];
        if (deep) SetTableObservers(this);
    }

    public void AfterListener(ListenerDecl listener, int order)
    {
        if (deep) SetTableObservers(null);
        var writes = listener.Writes.Select(name => Diff(name, _before[name], WriteState(name))).ToList();
        Listeners.Add(new ListenerObservation(listener.Name, order, listener.Kind == ListenerKind.PerEntity, _reads, _previousReads,
            writes, _entities, _componentWrites, _componentReads, _enumerated));
        _current = null;
    }

    private void SetTableObservers(IComponentObserver? observer)
    {
        foreach (var slot in State.Tables.Values) slot.Table.Observer = observer;
        foreach (var name in State.Tables.Keys)
            if (runtime.Analysis.PreviousReadVariables.Contains(name)) State.PreviousTable(name).Observer = observer;
    }

    // ---- values

    private object? Value(string name)
    {
        if (State.Globals.TryGetValue(name, out var g)) return g.Box.Value;
        if (State.Tables.TryGetValue(name, out var t)) return WithPending(t.Table);
        if (State.EventQueues.TryGetValue(name, out var e)) return e.Queue.Items.ToArray();
        return name switch
        {
            "Time" => runtime.Time,
            "DeltaTime" => runtime.DeltaTime,
            "FrameCount" => runtime.FrameCount,
            "ScreenWidth" => runtime.ScreenWidth,
            "ScreenHeight" => runtime.ScreenHeight,
            "Keys" => runtime.Keys,
            "RunSeed" => runtime.RunSeed,
            BuiltinNames.Entities => runtime.Entities.Live.ToArray(),
            _ => null,
        };
    }

    private object? PreviousValue(string name)
    {
        if (State.Globals.ContainsKey(name)) return State.PreviousGlobal(name);
        if (State.Tables.ContainsKey(name)) return State.PreviousTable(name).Live;
        if (State.EventQueues.ContainsKey(name)) return State.PreviousEvents(name).Items.ToArray();
        return null;
    }

    /// <summary>A table's values as listeners see them: live ones plus those set on entities spawned this frame.</summary>
    private static ImmutableSortedDictionary<int, object?> WithPending(ComponentTable table) =>
        table.PendingCount == 0 ? table.Live : table.Live.SetItems(table.SnapshotPending());

    private sealed record EntitiesState(int NextId, int[] PendingDestroy);

    /// <summary>An event queue's length, kept apart from an int global's value.</summary>
    private sealed record EventCount(int Count);

    private object? WriteState(string name)
    {
        if (State.Globals.TryGetValue(name, out var g)) return g.Box.Value;
        if (State.Tables.TryGetValue(name, out var t)) return WithPending(t.Table);
        if (State.EventQueues.TryGetValue(name, out var e)) return new EventCount(e.Queue.Count);
        if (name == BuiltinNames.Entities) return new EntitiesState(runtime.Entities.NextId, [.. runtime.Entities.PendingDestroy]);
        return null;
    }

    private static VariableWrite Diff(string name, object? before, object? after)
    {
        switch (before)
        {
            case ImmutableSortedDictionary<int, object?> b when after is ImmutableSortedDictionary<int, object?> a:
            {
                var changes = new List<EntityChange>();
                var more = 0;
                if (!ReferenceEquals(a, b))
                {
                    foreach (var id in b.Keys.Union(a.Keys).Order())
                    {
                        var existed = b.TryGetValue(id, out var was);
                        var exists = a.TryGetValue(id, out var now);
                        if (existed == exists && Equals(was, now)) continue;
                        if (changes.Count < MaxEntries) changes.Add(new EntityChange(id, was, now, existed, exists));
                        else more++;
                    }
                }
                return new VariableWrite(name, "component", null, null, changes, more, [], 0, [], []);
            }
            case EventCount count when after is EventCount newCount:
                return new VariableWrite(name, "event", count.Count, newCount.Count, [], 0, [], 0, [], []); // payloads filled in by the caller
            case EntitiesState b when after is EntitiesState a:
                return new VariableWrite(name, "entities", null, null, [], 0, [], 0,
                    Enumerable.Range(b.NextId, a.NextId - b.NextId).ToList(), a.PendingDestroy.Except(b.PendingDestroy).Order().ToList());
            default:
                return new VariableWrite(name, "global", before, after, [], 0, [], 0, [], []);
        }
    }

    // ---- deep mode

    public void Read(ComponentTable table, int entity, object? value)
    {
        if (_current is null || !_readKeys.Add((table.Name, entity, table.ReadOnly))) return;
        _componentReads.Add(new ComponentRead(table.Name, entity, value, table.ReadOnly));
    }

    public void Wrote(ComponentTable table, int entity, object? before, object? after)
    {
        if (_current is null) return;
        _componentWrites.Add(new ComponentWrite(table.Name, entity, before, after, before is not null, SourceOfWrite(table.Name)));
    }

    public void Enumerated(ComponentTable table)
    {
        if (_current is not null) _enumerated.Add(table.ReadOnly ? $"Previous({table.Name})" : table.Name);
    }

    /// <summary>
    /// The fragment line that made a write: the innermost stack frame in a fragment. Per-entity listeners write back
    /// through the generated dispatcher, so their writes fall back to the listener's write sites for the component.
    /// </summary>
    private SourceLocation? SourceOfWrite(string component)
    {
        var fragments = runtime.Analysis.Source.Fragments;
        foreach (var frame in new StackTrace(2, true).GetFrames())
        {
            if (frame.GetMethod()?.Name.StartsWith("__", StringComparison.Ordinal) == true) break; // a generated dispatcher writing back
            var file = frame.GetFileName();
            if (file is null) continue;
            var name = Path.GetFileNameWithoutExtension(file);
            var fragment = fragments.FirstOrDefault(f => f.Name == name);
            if (fragment is null) continue;
            var line = frame.GetFileLineNumber();
            if (line <= 0) continue;
            if (!_sourceLines.TryGetValue(name, out var lines)) _sourceLines[name] = lines = fragment.Text.Split('\n');
            var text = line <= lines.Length ? lines[line - 1].Trim() : "";
            return new SourceLocation(name, line, Math.Max(1, frame.GetFileColumnNumber()), text);
        }
        return SourceSites.Writes(_current!, component).FirstOrDefault();
    }
}

public sealed partial class RippleRuntime
{
    /// <summary>A runtime for sandbox replays: shares the compiled program (without owning it), records nothing.</summary>
    private RippleRuntime(CompiledProgram program, RuntimeOptions options, bool sandbox) : this(program, options)
    {
        _borrowedProgram = sandbox;
        _recording = false;
    }

    /// <summary>
    /// A separate runtime with its own state, restored from the start of <paramref name="frame"/> and running a fresh
    /// instance of the current program (HISTORY_SPEC H5). The live runtime is never touched. Null if the frame is not
    /// recorded (or its snapshot is from a timeline that has since changed).
    /// </summary>
    public RippleRuntime? CreateSandbox(long frame)
    {
        StateSnapshot start;
        CompiledProgram program;
        lock (Sync)
        {
            if (Record(frame) is not { SnapshotValid: true } record) return null;
            start = record.Snapshot;
            program = _program;
        }
        var sandbox = new RippleRuntime(program, Options with { ThrowOnListenerError = false }, sandbox: true);
        sandbox.Restore(start);
        return sandbox;
    }

    /// <summary>
    /// Replays one recorded frame in a sandbox with the current code: its host edits and input are applied to its start
    /// snapshot, and every listener run is observed with real values. <paramref name="deep"/> also tags every component read
    /// and write with its entity and source line.
    /// </summary>
    public SandboxReplay? ReplayFrame(long frame, bool deep = false)
    {
        IReadOnlyList<HostEdit> edits;
        InputState input;
        lock (Sync)
        {
            if (Record(frame) is not { SnapshotValid: true } record) return null;
            edits = record.HostEdits;
            input = record.Input;
        }
        var clock = Stopwatch.StartNew();
        using var sandbox = CreateSandbox(frame);
        if (sandbox is null) return null;
        var observer = new FrameObserver(sandbox, deep);
        foreach (var edit in edits) edit.Apply(sandbox);
        sandbox.Observer = observer;
        var report = sandbox.RunFrame(input);
        sandbox.Observer = null;

        var payloads = report.Trace?.EndOfFrame.Payloads ?? new Dictionary<string, IReadOnlyList<object?>>();
        // Each run's emitted payloads, in order: the frame's payloads split by how many items each run added.
        var offsets = new Dictionary<string, int>(StringComparer.Ordinal);
        var listeners = observer.Listeners.Select(o => o with
        {
            Writes = o.Writes.Select(w =>
            {
                if (w.Kind != "event" || w.Before is not int from || w.After is not int to || to <= from) return w;
                var all = payloads.GetValueOrDefault(w.Variable) ?? [];
                var emitted = all.Skip(from).Take(Math.Min(to - from, FrameObserver.MaxEntries)).ToList();
                offsets[w.Variable] = to;
                return w with { Emitted = emitted, MoreEmitted = to - from - emitted.Count };
            }).ToList(),
        }).ToList();
        return new SandboxReplay(frame, CodeVersion, deep, listeners, payloads,
            report.Trace?.EndOfFrame.EventsEmitted ?? new Dictionary<string, int>(), edits, input, clock.Elapsed.TotalMilliseconds);
    }
}
