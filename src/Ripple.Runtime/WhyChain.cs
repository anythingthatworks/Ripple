using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Runtime;

/// <summary>"Why is <see cref="Variable"/> (or Variable[<see cref="Entity"/>]) what it is at the end of <see cref="Frame"/>?"</summary>
public sealed record WhyQuestion(string Variable, long Frame, int? Entity = null);

/// <param name="Kind">"functions", "definition", "input", "spawn", "hostEdit", "initial" or "beforeHistory".</param>
public sealed record WhyBy(string Kind, string? Name);

/// <summary>One variable a contributing function read (at the start of the instant), with the question that explains it.</summary>
public sealed record WhyRead(string Variable, int? Entity, object? Value, WhyQuestion? Why);

/// <summary>What invoked a contributing function: a happening (on set) or a change (on change), and how to explain it.</summary>
/// <param name="Kind">"set", "change", "deferred set" or "deferred change".</param>
public sealed record WhyTrigger(string Kind, IReadOnlyList<string> Variables, string Description, WhyQuestion? Why);

/// <summary>One function invocation's part in a settled value (TRIGGERS_SPEC 7.5).</summary>
/// <param name="Kind">"set" or "add".</param>
/// <param name="Value">For a set, the value set; for an add, the amount added when it can be worked out, else the writer's value.</param>
/// <param name="Label">The reaction's label ("each frame, per Position, Velocity"), shown instead of its id.</param>
public sealed record WhyContribution(string Function, int Invocation, string Kind, object? Value, WhyTrigger Trigger, IReadOnlyList<SourceLocation> Lines,
    string? Label = null)
{
    public string Shown => Label is { Length: > 0 } label ? label : Function;
}

/// <summary>One step of a why chain: how a value was decided in the instant it last changed, and from what.</summary>
/// <param name="Frame">The instant the value last changed in (for "beforeHistory": the oldest recorded one).</param>
/// <param name="Conflict">More than one function set it in that instant; the last in schedule order won.</param>
public sealed record WhyStep(
    string Id, string Variable, int? Entity, long Frame, WhyBy By, object? Before, object? After,
    IReadOnlyList<WhyContribution> Contributions, IReadOnlyList<WhyRead> Reads, bool Conflict, string Summary);

/// <summary>
/// Builds why chains one step at a time from the recorded traces (TRIGGERS_SPEC 7.5): the instant a value last changed, its
/// start value, the set and add contributions that settled it, the happening or change that invoked each contributing
/// function, and what those functions read.
/// </summary>
public sealed class WhyChain(RippleRuntime runtime)
{
    private const int MaxReads = 24;

    public WhyStep? Step(WhyQuestion question)
    {
        var oldest = runtime.Oldest;
        if (question.Frame < oldest || question.Frame > runtime.Head) return null;
        var variable = question.Variable;
        if (BuiltinNames.Inputs.ContainsKey(variable)) return InputStep(question, oldest);

        for (var w = question.Frame; w >= oldest; w--)
        {
            if (runtime.FindTrace(w) is not { } trace) break;
            var settled = trace.Settled.FirstOrDefault(s => s.Variable == variable && s.Entity == question.Entity);
            if (settled is { Changed: true })
                return settled.Contributions.Count > 0 && settled.Contributions.All(c => c.Kind == "define")
                    ? DefinitionStep(question with { Frame = w }, settled.Start, settled.Settled)
                    : FunctionsStep(question with { Frame = w }, trace, settled);
            if (settled is null && question.Entity is null && trace.Settled.Any(s => s.Variable == variable && s.Changed))
                return TableStep(question with { Frame = w }, trace);
            if (trace.Delivered.LastOrDefault(p => p.OnlyFunction is null && p.Change && p.Variable == variable && (question.Entity is null || p.Entity == question.Entity)) is { } d)
                return DeliveredStep(question with { Frame = w }, d);
        }
        // A definition explains itself whenever it last changed: by what it is defined from, as of now.
        if (runtime.Analysis.Definitions.ContainsKey(variable))
        {
            var value = ValueAfter(question.Frame, variable, question.Entity);
            return DefinitionStep(question, value, value);
        }
        return BeforeHistory(question, oldest);
    }

    // ---- kinds of steps

    private WhyStep FunctionsStep(WhyQuestion question, FrameTrace trace, SettledValue settled)
    {
        var contributions = settled.Contributions.Select(c => Contribution(question, trace, c)).ToList();
        var reads = Reads(question.Frame, contributions.Select(c => c.Function).Distinct());
        var label = Label(question.Variable, question.Entity);

        // "Score = 0 → 200: 0 + 100 from ScoreOnHit (invoked by LastHit write #1) + 100 from ScoreOnHit (invoked by LastHit write #2)"
        var lastSet = contributions.LastOrDefault(c => c.Kind == "set");
        var parts = new List<string>
        {
            lastSet is null ? $"{Show(settled.Start)} at the start" : $"{Show(lastSet.Value)} set by {lastSet.Shown} ({lastSet.Trigger.Description})",
        };
        foreach (var c in contributions.Where(c => c.Kind == "add"))
            parts.Add($"+ {Show(c.Value)} from {c.Shown} ({c.Trigger.Description})");
        var summary = $"{label} = {Show(settled.Settled)} in frame {question.Frame}: " + string.Join(" ", parts);
        if (settled.Conflict)
            summary += $". Conflict: {string.Join(", ", contributions.Where(c => c.Kind == "set").Select(c => c.Shown).Distinct())} all set it; the last one won.";
        return new WhyStep(Id(question), question.Variable, question.Entity, question.Frame, new WhyBy("functions", null),
            settled.Start, settled.Settled, contributions, reads, settled.Conflict, summary);
    }

    /// <summary>
    /// A defined variable is what its definition computes from the settled values it reads (REACTIONS_SPEC 3.2): "GameOver is
    /// true because Lives is 0". Each read is explained in the same frame, since definitions see settled values.
    /// </summary>
    private WhyStep DefinitionStep(WhyQuestion question, object? before, object? after)
    {
        var definition = runtime.Analysis.Definitions[question.Variable];
        var entity = definition.PerEntity ? question.Entity : null;
        var reads = new List<WhyRead>();
        foreach (var name in definition.Reads.Where(r => r != question.Variable).Distinct().Order(StringComparer.Ordinal).Take(MaxReads))
        {
            var perEntity = entity is not null && runtime.Analysis.Variables.TryGetValue(name, out var v) && v.PerEntity;
            var value = ValueAfter(question.Frame, name, perEntity ? entity : null);
            var why = BuiltinNames.Inputs.ContainsKey(name) && !name.StartsWith("Key", StringComparison.Ordinal) ? null : new WhyQuestion(name, question.Frame, perEntity ? entity : null);
            reads.Add(new WhyRead(name, perEntity ? entity : null, value, why));
        }
        var label = Label(question.Variable, question.Entity);
        var because = reads.Count == 0 ? "" : " because " + string.Join(" and ", reads.Select(r => $"{Label(r.Variable, r.Entity)} is {Show(r.Value)}"));
        var sum = definition.Additive ? $" (the sum of {definition.Parts.Count} parts)" : "";
        var summary = $"{label} is {Show(after)}{sum}{because} (frame {question.Frame}).";
        return new WhyStep(Id(question), question.Variable, question.Entity, question.Frame, new WhyBy("definition", definition.Parts.FirstOrDefault()?.Fragment),
            before, after, [], reads, false, summary);
    }

    /// <summary>A variable's value at the end of a frame: the next frame's start snapshot, or the current state at the head.</summary>
    private object? ValueAfter(long frame, string variable, int? entity)
    {
        object? value;
        if (runtime.StateAt(frame) is { } next)
            value = BuiltinNames.Inputs.ContainsKey(variable) ? InputIn(next, variable) : ValueIn(next, variable, entity);
        else if (BuiltinNames.Inputs.ContainsKey(variable)) value = runtime.InputValue(variable);
        else if (runtime.State.Globals.ContainsKey(variable)) value = runtime.GetGlobal(variable);
        else if (runtime.State.Tables.ContainsKey(variable))
            value = entity is { } e ? runtime.GetComponent(variable, new Entity(e)) : runtime.EntitiesWith(variable).Count;
        else value = null;
        return value is System.Collections.Immutable.ImmutableSortedDictionary<int, object?> table ? table.Count : value;
    }

    /// <summary>A component as a whole: which entries changed, and who wrote them.</summary>
    private WhyStep TableStep(WhyQuestion question, FrameTrace trace)
    {
        var entries = trace.Settled.Where(s => s.Variable == question.Variable && s.Changed).ToList();
        var contributions = entries.SelectMany(s => s.Contributions).DistinctBy(c => c.Invocation)
            .Select(c => Contribution(question, trace, c)).ToList();
        var writers = string.Join(", ", contributions.Select(c => c.Shown).Distinct());
        return new WhyStep(Id(question), question.Variable, null, question.Frame, new WhyBy("functions", null), null, entries.Count,
            contributions, Reads(question.Frame, contributions.Select(c => c.Function).Distinct()), entries.Any(e => e.Conflict),
            $"{entries.Count} {question.Variable} entr{(entries.Count == 1 ? "y" : "ies")} changed in frame {question.Frame}, written by {writers}.");
    }

    private WhyContribution Contribution(WhyQuestion question, FrameTrace trace, Contribution c)
    {
        var invocation = trace.Invocations.FirstOrDefault(i => i.Index == c.Invocation);
        var trigger = invocation is null
            ? new WhyTrigger("set", [], "unknown trigger", null)
            : Trigger(question.Frame, trace, invocation);
        var value = c.Value;
        if (c.Kind == "add")
        {
            var own = trace.Happenings.Where(h => h.Invocation == c.Invocation && h.Variable == question.Variable && h.Entity == question.Entity).ToList();
            if (own.Count > 0 && Difference(own[^1].New, own[0].Old) is { } amount) value = amount;
        }
        var lines = runtime.Analysis.Listeners.TryGetValue(c.Function, out var l) ? SourceSites.Writes(l, question.Variable) : [];
        return new WhyContribution(c.Function, c.Invocation, c.Kind, value, trigger, lines, l is not null && l.Name.Contains(' ') ? l.Label : null); // a named reaction shows its name (D101)
    }

    private static WhyTrigger Trigger(long frame, FrameTrace trace, InvocationTrace invocation)
    {
        if (invocation.Happening is int index && trace.Happenings.FirstOrDefault(h => h.Index == index) is { } h)
        {
            var ordinal = trace.Happenings.Count(x => x.Variable == h.Variable && x.Index <= h.Index);
            var by = h.Writer switch
            {
                "$world" => "the world",
                "$init" => "its initializer",
                "$spawn" => "a spawn",
                "$host" => "a host edit",
                var w => w,
            };
            var label = Label(h.Variable, h.Entity);
            return new WhyTrigger(invocation.Trigger, [h.Variable], $"invoked by {label} write #{ordinal} from {by}",
                h.Invocation is null ? null : new WhyQuestion(h.Variable, frame, h.Entity));
        }
        var variables = string.Join(", ", invocation.Variables);
        return invocation.Trigger switch
        {
            "deferred set" => new WhyTrigger(invocation.Trigger, invocation.Variables, $"because {variables} was written last frame, frame {frame - 1} (Next)",
                new WhyQuestion(invocation.Variables[0], frame - 1, invocation.Entity)),
            _ => new WhyTrigger(invocation.Trigger, invocation.Variables,
                invocation.Trigger.StartsWith("deferred", StringComparison.Ordinal)
                    ? $"because {variables} changed last frame, frame {frame - 1} (Next){(invocation.Entity is { } d ? $" for #{d}" : "")}"
                    : $"invoked by a change of {variables}{(invocation.Entity is { } e ? $" for #{e}" : "")}",
                invocation.Variables.Count == 1 && !BuiltinNames.Inputs.ContainsKey(invocation.Variables[0])
                    ? new WhyQuestion(invocation.Variables[0], invocation.Trigger.StartsWith("deferred") ? frame - 1 : frame, invocation.Entity)
                    : null),
        };
    }

    private WhyStep DeliveredStep(WhyQuestion question, PendingTrigger delivered)
    {
        // A definition that changed when entities came or went (at the end of the last frame), or after a host edit.
        if (runtime.Analysis.Definitions.ContainsKey(question.Variable) && delivered.Writer is "$definition" or "$spawn" or "$init")
            return DefinitionStep(question with { Frame = question.Frame - 1 }, delivered.Old, delivered.New);
        var (kind, text) = delivered.Writer switch
        {
            "$spawn" => ("spawn", $"{Label(question.Variable, delivered.Entity)} was initialized when its entity was spawned, at the end of frame {question.Frame - 1}."),
            "$init" => ("initial", $"{question.Variable} was created by a reload before frame {question.Frame} and has its initial value."),
            _ => ("hostEdit", $"{Label(question.Variable, delivered.Entity)} was changed from outside the program (a host edit) before frame {question.Frame}."),
        };
        return new WhyStep(Id(question), question.Variable, delivered.Entity, question.Frame, new WhyBy(kind, delivered.Writer),
            delivered.Old, delivered.New, [], [], false, text);
    }

    /// <summary>Inputs come from the world: time from the clock, keys from the keyboard (the tape when replaying).</summary>
    private WhyStep InputStep(WhyQuestion question, long oldest)
    {
        var variable = question.Variable;
        if (variable.StartsWith("Key", StringComparison.Ordinal) && Enum.TryParse<Key>(variable[3..], out var key))
        {
            for (var w = question.Frame; w >= oldest; w--)
            {
                if (runtime.Record(w) is not { } record) break;
                var before = record.Snapshot.Keys.Down(key);
                var after = record.Input.Down(key);
                if (before == after) continue;
                return new WhyStep(Id(question with { Frame = w }), variable, null, w, new WhyBy("input", "keyboard"), before, after, [], [], false,
                    $"{variable} came from the keyboard in frame {w}: {key} was {(after ? "pressed" : "released")}.");
            }
            return BeforeHistory(question, oldest);
        }
        var value = runtime.Record(question.Frame + 1)?.Snapshot is { } next ? InputIn(next, variable) : runtime.InputValue(variable);
        return new WhyStep(Id(question), variable, null, question.Frame, new WhyBy("input", "world"), null, value, [], [], false,
            variable switch
            {
                "Time" or "DeltaTime" or "FrameCount" => $"{variable} is written by the world at the start of every frame.",
                "Started" => "Started is set by the world in the first frame.",
                _ => $"{variable} is set by the world.",
            });
    }

    private WhyStep BeforeHistory(WhyQuestion question, long oldest)
    {
        var start = runtime.Record(oldest)?.Snapshot;
        var value = start is null ? null : ValueIn(start, question.Variable, question.Entity);
        var initial = oldest == 0;
        return new WhyStep(Id(question), question.Variable, question.Entity, oldest, new WhyBy(initial ? "initial" : "beforeHistory", null), value, value, [], [], false,
            initial
                ? $"{Label(question.Variable, question.Entity)} has had this value since the program started."
                : $"{Label(question.Variable, question.Entity)} is unchanged since frame {oldest}, the oldest in history.");
    }

    // ---- what the contributing functions read: the state at the start of the instant

    private List<WhyRead> Reads(long frame, IEnumerable<string> functions)
    {
        var reads = new List<WhyRead>();
        var start = runtime.Record(frame)?.Snapshot;
        foreach (var name in functions.Where(runtime.Analysis.Listeners.ContainsKey).SelectMany(f => runtime.Analysis.Listeners[f].Reads).Distinct().Order(StringComparer.Ordinal))
        {
            if (reads.Count >= MaxReads) break;
            if (BuiltinNames.Inputs.ContainsKey(name))
            {
                reads.Add(new WhyRead(name, null, start is null ? null : InputIn(start, name), name.StartsWith("Key") ? new WhyQuestion(name, frame) : null));
                continue;
            }
            var value = start is null ? null : ValueIn(start, name, null);
            if (value is System.Collections.Immutable.ImmutableSortedDictionary<int, object?> table) value = table.Count;
            reads.Add(new WhyRead(name, null, value, frame > 0 ? new WhyQuestion(name, frame - 1) : null));
        }
        return reads;
    }

    // ---- helpers

    private static object? ValueIn(StateSnapshot snapshot, string variable, int? entity)
    {
        if (snapshot.Globals.FirstOrDefault(g => g.Name == variable) is { } global) return global.Value;
        if (snapshot.Table(variable) is { } table)
            return entity is null ? table.Live : table.Live.TryGetValue(entity.Value, out var value) ? value : null;
        if (variable == BuiltinNames.Screen) return snapshot.Screen.Count;
        return null;
    }

    private static object? InputIn(StateSnapshot snapshot, string name) => name switch
    {
        "Time" => snapshot.Time,
        "FrameCount" => snapshot.FrameCount,
        "ScreenWidth" => snapshot.ScreenWidth,
        "ScreenHeight" => snapshot.ScreenHeight,
        "Started" => snapshot.Started,
        "Clients" => snapshot.Keys.Clients,
        _ when name.StartsWith("Key", StringComparison.Ordinal) && Enum.TryParse<Key>(name[3..], out var key) => snapshot.Keys.Down(key),
        _ => null,
    };

    /// <summary>How much an add added: <paramref name="after"/> − <paramref name="before"/> for numbers and vectors, the new commands for a draw list.</summary>
    private static object? Difference(object? after, object? before) => (after, before) switch
    {
        (int a, int b) => a - b,
        (long a, long b) => a - b,
        (float a, float b) => a - b,
        (double a, double b) => a - b,
        (System.Numerics.Vector2 a, System.Numerics.Vector2 b) => a - b,
        (DrawList a, DrawList b) => $"{a.Count - b.Count} draw command{(a.Count - b.Count == 1 ? "" : "s")}",
        _ => null,
    };

    private static string Show(object? value) => value switch
    {
        null => "null",
        bool b => b ? "true" : "false",
        float f => f.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
        double d => d.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
        DrawList list => $"{list.Count} draw commands",
        _ => value.ToString() ?? "",
    };

    private static string Id(WhyQuestion q) => $"{q.Variable}{(q.Entity is { } e ? $"[{e}]" : "")}@{q.Frame}";

    private static string Label(string variable, int? entity) => entity is { } e ? $"{variable}[#{e}]" : variable;
}
