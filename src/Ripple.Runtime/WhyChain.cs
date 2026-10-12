using System.Collections.Immutable;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Runtime;

/// <summary>
/// "Why is <see cref="Variable"/> (or Variable[<see cref="Entity"/>]) what it is at the end of <see cref="Frame"/>?"
/// <see cref="BeforeOrder"/> asks instead about the value a listener saw: the value in frame <see cref="Frame"/> just
/// before the listener at that position in the execution order ran.
/// </summary>
public sealed record WhyQuestion(string Variable, long Frame, int? Entity = null, int? BeforeOrder = null);

/// <param name="Kind">"listener", "input", "spawn", "hostEdit", "initial" or "beforeHistory".</param>
public sealed record WhyBy(string Kind, string? Name);

/// <summary>One variable the deciding listener read, with its value and the question that explains it in turn.</summary>
public sealed record WhyRead(string Variable, int? Entity, object? Value, bool Previous, WhyQuestion? Why);

/// <summary>One step of a why chain (HISTORY_SPEC H6): who set the value, when, from what to what, where, and from what.</summary>
/// <param name="Frame">The frame the value last changed in (for "beforeHistory": the oldest recorded frame).</param>
/// <param name="Order">The deciding listener's position in that frame's execution order.</param>
public sealed record WhyStep(
    string Id, string Variable, int? Entity, long Frame, int? Order, WhyBy By,
    object? Before, object? After, IReadOnlyList<SourceLocation> Lines, IReadOnlyList<WhyRead> Reads, string Summary);

/// <summary>
/// Builds why chains one step at a time (HISTORY_SPEC H6). Snapshots say when a value last changed; a deep sandbox replay
/// of that frame says which listener changed it, from what, on which line, and what it read. Replays are cached, so
/// expanding a chain re-runs each frame once.
/// </summary>
public sealed class WhyChain(RippleRuntime runtime)
{
    private const int CacheSize = 12;
    private const int MaxReadsPerTable = 16;
    private readonly LinkedList<(long Frame, int CodeVersion, ulong Hash, SandboxReplay Replay)> _cache = new();
    private readonly object _gate = new();

    public WhyStep? Step(WhyQuestion question)
    {
        var analysis = runtime.Analysis;
        var variable = question.Variable;
        var oldest = runtime.Oldest;
        if (question.Frame < oldest || question.Frame > runtime.Head) return null;

        if (variable == "Keys") return InputStep(question, oldest);
        var isEvent = analysis.Variables.TryGetValue(variable, out var decl) && decl.Kind == VariableKind.Event;

        // 1. Inside the asked frame, before a given listener: a change earlier in that frame decides.
        if (question.BeforeOrder is { } order || isEvent)
        {
            var limit = question.BeforeOrder ?? int.MaxValue;
            if (LastWriter(question.Frame, variable, question.Entity, limit) is { } found)
                return ListenerStep(question, question.Frame, found.Replay, found.Observation, found.Before, found.After, found.Lines);
            if (isEvent)
                return new WhyStep(Id(question), variable, null, question.Frame, null, new WhyBy("initial", null), Array.Empty<object?>(), Array.Empty<object?>(), [], [],
                    $"No listener emitted {variable} in frame {question.Frame}{(question.BeforeOrder is null ? "" : " before that point")}.");
            // Host edits at the start of that frame come before every listener.
            if (HostEditStep(question, question.Frame) is { } edited) return edited;
            question = question with { Frame = question.Frame - 1, BeforeOrder = null };
            if (question.Frame < oldest) return BeforeHistory(question with { Frame = oldest }, oldest);
        }

        // 2. The last frame at or before the asked one in which the value changed.
        for (var w = question.Frame; w >= oldest; w--)
        {
            var start = runtime.Record(w)?.Snapshot;
            var end = runtime.StateAt(w);
            if (start is null || end is null) break;
            var before = ValueIn(start, variable, question.Entity, out var hadBefore);
            var after = ValueIn(end, variable, question.Entity, out var hasAfter);
            if (hadBefore == hasAfter && SameValue(before, after)) continue;

            if (LastWriter(w, variable, question.Entity, int.MaxValue) is { } found)
                return ListenerStep(question with { Frame = w }, w, found.Replay, found.Observation, found.Before, found.After, found.Lines);
            if (HostEditStep(question with { Frame = w }, w) is { } edited) return edited;
            // Changed only by the runtime at the end of the frame: a host spawn or the entity's own spawn/destroy.
            return new WhyStep(Id(question), variable, question.Entity, w, null, new WhyBy("spawn", null), hadBefore ? before : null, hasAfter ? after : null, [], [],
                hasAfter ? $"{Label(variable, question.Entity)} appeared at the end of frame {w}." : $"{Label(variable, question.Entity)} was removed at the end of frame {w}.");
        }
        return BeforeHistory(question, oldest);
    }

    // ---- kinds of steps

    private WhyStep ListenerStep(WhyQuestion question, long frame, SandboxReplay replay, ListenerObservation run, object? before, object? after, IReadOnlyList<SourceLocation> lines)
    {
        var reads = Reads(frame, run, question.Entity);
        var label = Label(question.Variable, question.Entity);
        return new WhyStep(Id(question), question.Variable, question.Entity, frame, run.Order, new WhyBy("listener", run.Listener), before, after, lines, reads,
            $"{label} set by {run.Listener} in frame {frame} (#{run.Order + 1})");
    }

    private WhyStep? HostEditStep(WhyQuestion question, long frame)
    {
        if (runtime.Record(frame) is not { } record) return null;
        var edit = record.HostEdits.LastOrDefault(e => e.Variables.Contains(question.Variable) &&
            (question.Entity is null || e is not SetComponentEdit c || c.Entity == question.Entity));
        if (edit is null) return null;
        var start = record.Snapshot;
        var before = ValueIn(start, question.Variable, question.Entity, out _);
        var after = runtime.StateAt(frame) is { } end ? ValueIn(end, question.Variable, question.Entity, out _) : null;
        var kind = edit is SpawnEdit ? "spawn" : "hostEdit";
        return new WhyStep(Id(question), question.Variable, question.Entity, frame, null, new WhyBy(kind, edit.GetType().Name.Replace("Edit", "")), before, after, [], [],
            $"{Label(question.Variable, question.Entity)} was changed from outside the program (a host edit) before frame {frame}.");
    }

    private WhyStep InputStep(WhyQuestion question, long oldest)
    {
        for (var w = question.Frame; w >= oldest; w--)
        {
            if (runtime.Record(w) is not { } record) break;
            var previous = record.Snapshot.Keys;
            if (Equals(previous, record.Input)) continue;
            return new WhyStep(Id(question), "Keys", null, w, null, new WhyBy("input", "keyboard"), previous, record.Input, [], [],
                $"Keys came from the keyboard in frame {w}: {Describe(record.Input)}");
        }
        return BeforeHistory(question, oldest);
    }

    private WhyStep BeforeHistory(WhyQuestion question, long oldest)
    {
        var start = runtime.Record(oldest)?.Snapshot;
        var value = start is null ? null : question.Variable == "Keys" ? start.Keys : ValueIn(start, question.Variable, question.Entity, out _);
        var initial = oldest == 0;
        return new WhyStep(Id(question), question.Variable, question.Entity, oldest, null, new WhyBy(initial ? "initial" : "beforeHistory", null), value, value, [], [],
            initial
                ? $"{Label(question.Variable, question.Entity)} has had this value since the program started."
                : $"{Label(question.Variable, question.Entity)} is unchanged since frame {oldest}, the oldest in history.");
    }

    // ---- who wrote it

    private sealed record Writer(SandboxReplay Replay, ListenerObservation Observation, object? Before, object? After, IReadOnlyList<SourceLocation> Lines);

    /// <summary>The last listener in <paramref name="frame"/>, before position <paramref name="beforeOrder"/>, that changed the value.</summary>
    private Writer? LastWriter(long frame, string variable, int? entity, int beforeOrder)
    {
        if (Replay(frame) is not { } replay) return null;
        foreach (var run in replay.Listeners.Where(l => l.Order < beforeOrder).Reverse())
        {
            var write = run.Writes.FirstOrDefault(w => w.Variable == variable && w.Changed);
            if (write is null) continue;
            switch (write.Kind)
            {
                case "global":
                    return new Writer(replay, run, write.Before, write.After, StaticLines(run.Listener, variable));
                case "event":
                    return new Writer(replay, run, Array.Empty<object?>(), write.Emitted.ToArray(), StaticLines(run.Listener, variable));
                case "component" when entity is null:
                    return new Writer(replay, run, null, write.Changes.Count + write.MoreChanges, StaticLines(run.Listener, variable));
                case "component":
                    var deep = run.ComponentWrites.Where(c => c.Component == variable && c.Entity == entity).ToList();
                    var change = write.Changes.FirstOrDefault(c => c.Entity == entity);
                    if (change is null && deep.Count == 0) continue;
                    var lines = deep.Select(d => d.Location).OfType<SourceLocation>().DistinctBy(l => (l.Fragment, l.Line)).ToList();
                    if (lines.Count == 0) lines = StaticLines(run.Listener, variable).ToList();
                    return new Writer(replay, run, change is { Existed: true } ? change.Before : deep.FirstOrDefault()?.Before,
                        change?.After ?? deep.LastOrDefault()?.After, lines);
            }
        }
        return null;
    }

    private IReadOnlyList<SourceLocation> StaticLines(string listener, string variable) =>
        runtime.Analysis.Listeners.TryGetValue(listener, out var l) ? SourceSites.Writes(l, variable) : [];

    // ---- what it read

    private List<WhyRead> Reads(long frame, ListenerObservation run, int? entity)
    {
        var analysis = runtime.Analysis;
        var reads = new List<WhyRead>();
        if (!analysis.Listeners.TryGetValue(run.Listener, out var listener)) return reads;
        var order = run.Order;

        if (run.PerEntity && entity is { } e)
        {
            // One entity's run: its component parameters, then the other variables it reads.
            foreach (var p in listener.Params)
            {
                var source = p.IsPrevious ? run.PreviousReads.GetValueOrDefault(p.Component) : run.Reads.GetValueOrDefault(p.Component);
                var value = source is ImmutableSortedDictionary<int, object?> map && map.TryGetValue(e, out var v) ? v : null;
                reads.Add(new WhyRead(p.Component, e, value, p.IsPrevious,
                    p.IsPrevious ? new WhyQuestion(p.Component, frame - 1, e) : new WhyQuestion(p.Component, frame, e, order)));
            }
            foreach (var name in listener.Reads.Where(r => listener.Params.All(p => p.Component != r)))
                reads.Add(Plain(name, run.Reads.GetValueOrDefault(name), false, frame, order));
            foreach (var name in listener.PreviousReads.Where(r => listener.Params.All(p => p.Component != r)))
                reads.Add(Plain(name, run.PreviousReads.GetValueOrDefault(name), true, frame, order));
            return reads;
        }

        // A global listener: the entities it read one by one (deep mode), then whole variables.
        var perEntity = run.ComponentReads.GroupBy(r => (r.Component, r.Previous)).ToDictionary(g => g.Key, g => g.ToList());
        foreach (var name in listener.Reads.Concat(listener.PreviousReads.Select(p => "\u0001" + p)))
        {
            var previous = name[0] == '\u0001';
            var variable = previous ? name[1..] : name;
            if (perEntity.TryGetValue((variable, previous), out var entityReads))
            {
                foreach (var r in entityReads.Take(MaxReadsPerTable))
                    reads.Add(new WhyRead(variable, r.Entity, r.Value, previous,
                        previous ? new WhyQuestion(variable, frame - 1, r.Entity) : new WhyQuestion(variable, frame, r.Entity, order)));
                if (!run.Enumerated.Contains(previous ? $"Previous({variable})" : variable)) continue;
            }
            reads.Add(Plain(variable, previous ? run.PreviousReads.GetValueOrDefault(variable) : run.Reads.GetValueOrDefault(variable), previous, frame, order));
        }
        return reads;
    }

    private WhyRead Plain(string name, object? value, bool previous, long frame, int order)
    {
        // Time, DeltaTime, FrameCount and RunSeed come from the clock and the run, not from any listener.
        if (name is "Time" or "DeltaTime" or "FrameCount" or "RunSeed" or "ScreenWidth" or "ScreenHeight")
            return new WhyRead(name, null, value, previous, null);
        if (name == "Keys") return new WhyRead(name, null, value, previous, new WhyQuestion("Keys", frame));
        return new WhyRead(name, null, value, previous, previous ? new WhyQuestion(name, frame - 1) : new WhyQuestion(name, frame, null, order));
    }

    // ---- snapshots and replays

    private static object? ValueIn(StateSnapshot snapshot, string variable, int? entity, out bool present)
    {
        present = true;
        if (snapshot.Globals.FirstOrDefault(g => g.Name == variable) is { } global) return global.Value;
        if (snapshot.Table(variable) is { } table)
        {
            if (entity is null) return table.Live;
            present = table.Live.TryGetValue(entity.Value, out var value);
            return value;
        }
        if (variable == BuiltinNames.Entities) return snapshot.Entities;
        present = false;
        return null;
    }

    private static bool SameValue(object? a, object? b) =>
        ReferenceEquals(a, b) || (a is not ImmutableSortedDictionary<int, object?> && a is not EntitySnapshot && Equals(a, b)) ||
        (a is EntitySnapshot x && b is EntitySnapshot y && x.NextId == y.NextId && x.Live.SequenceEqual(y.Live));

    private SandboxReplay? Replay(long frame)
    {
        if (runtime.Record(frame) is not { } record) return null;
        var key = (frame, record.CodeVersion, record.Hash?.Combined ?? 0UL);
        lock (_gate)
        {
            var hit = _cache.FirstOrDefault(c => (c.Frame, c.CodeVersion, c.Hash) == key);
            if (hit.Replay is not null)
            {
                _cache.Remove(hit);
                _cache.AddFirst(hit);
                return hit.Replay;
            }
        }
        var replay = runtime.ReplayFrame(frame, deep: true);
        if (replay is null) return null;
        lock (_gate)
        {
            _cache.AddFirst((key.frame, key.CodeVersion, key.Item3, replay));
            while (_cache.Count > CacheSize) _cache.RemoveLast();
        }
        return replay;
    }

    private static string Id(WhyQuestion q) => $"{q.Variable}{(q.Entity is { } e ? $"[{e}]" : "")}@{q.Frame}{(q.BeforeOrder is { } o ? $"<{o}" : "")}";

    private static string Label(string variable, int? entity) => entity is { } e ? $"{variable}[#{e}]" : variable;

    private static string Describe(InputState input) =>
        input.DownKeys.Count == 0 && input.ReleasedKeys.Count == 0 ? "no keys"
            : string.Join(", ", new[]
            {
                input.DownKeys.Count > 0 ? "down " + string.Join(" ", input.DownKeys.Order()) : null,
                input.PressedKeys.Count > 0 ? "pressed " + string.Join(" ", input.PressedKeys.Order()) : null,
                input.ReleasedKeys.Count > 0 ? "released " + string.Join(" ", input.ReleasedKeys.Order()) : null,
            }.OfType<string>());
}
