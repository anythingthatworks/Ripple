using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Ripple.Runtime;

namespace Ripple.Editor;

/// <summary>
/// The history routes (HISTORY_SPEC H7): transport control, the recorded frames, values at a past frame, sandbox replays
/// and the why chain.
/// </summary>
internal static class HistoryRoutes
{
    public static void Map(WebApplication app, ProgramHost host)
    {
        var runtime = host.Runtime;

        app.MapPost("/api/control", async (HttpRequest request) =>
        {
            JsonNode? body;
            try { body = await JsonNode.ParseAsync(request.Body); }
            catch (JsonException) { body = null; }
            var action = Text(body, "action");
            switch (action)
            {
                case "pause": runtime.Pause(); break;
                case "resume" or "play": runtime.Resume(); break;
                case "step":
                    if (!runtime.Step()) return Results.Conflict(Error("Step is only available while paused.", runtime));
                    break;
                case "stepBack":
                    if (!runtime.StepBack()) return Results.Conflict(Error(runtime.Paused ? "This is the oldest recorded frame." : "Step back is only available while paused.", runtime));
                    break;
                case "seek":
                    if (Long(body, "frame") is not { } frame) return Results.BadRequest(Error("Expected { \"action\": \"seek\", \"frame\": N }.", runtime));
                    if (!runtime.Seek(frame)) return Results.Conflict(Error($"Frame {frame} is not in the history ({runtime.Oldest}–{runtime.Head}).", runtime));
                    break;
                case "head": runtime.GoToHead(); break;
                case "oldest":
                    if (!runtime.Seek(runtime.Oldest)) return Results.Conflict(Error("Nothing is recorded yet.", runtime));
                    break;
                case "speed":
                    if (Double(body, "scale") is not { } scale || !runtime.SetSpeed((float)scale))
                        return Results.BadRequest(Error("Expected { \"action\": \"speed\", \"scale\": 1 | 0.5 | 0.25 | 0.1 }.", runtime));
                    break;
                case "loop":
                    if (!runtime.SetLoop(Long(body, "from"), Long(body, "to")))
                        return Results.Conflict(Error("The loop must lie inside the history.", runtime));
                    break;
                case "loopOff": runtime.LoopOff(); break;
                case "takeOver": runtime.TakeOver(); break;
                default:
                    return Results.BadRequest(Error("Expected { \"action\": \"pause\" | \"resume\" | \"step\" | \"stepBack\" | \"seek\" | \"head\" | \"oldest\" | \"speed\" | \"loop\" | \"loopOff\" | \"takeOver\" }.", runtime));
            }
            return Results.Text(Status(runtime).ToJsonString(), "application/json");
        });

        app.MapGet("/api/history", () =>
        {
            var history = runtime.History();
            var status = Status(runtime, history);
            status["cut"] = history.Cut;
            status["codeVersion"] = history.CodeVersion;
            status["frames"] = new JsonArray(history.Frames.Select(f => (JsonNode)new JsonObject
            {
                ["frame"] = f.Frame,
                ["durationMs"] = Math.Round(f.DurationMs, 4),
                ["codeVersion"] = f.CodeVersion,
                ["stale"] = f.Stale,
                ["diverged"] = f.Diverged,
            }).ToArray());
            return Results.Text(status.ToJsonString(), "application/json");
        });

        app.MapGet("/api/frames/{n:long}/trace", (long n) =>
        {
            if (runtime.FindTrace(n) is not { } trace)
                return Results.NotFound(new { error = $"Frame {n} is not in the history." });
            return Results.Text(TraceJson(trace, runtime.Record(n)).ToJsonString(), "application/json");
        });

        var why = new WhyChain(runtime);
        app.MapPost("/api/why", async (HttpRequest request) =>
        {
            JsonNode? body;
            try { body = await JsonNode.ParseAsync(request.Body); }
            catch (JsonException) { body = null; }
            if (Text(body, "variable") is not { } variable || Long(body, "frame") is not { } frame)
                return Results.BadRequest(new { error = "Expected { \"variable\": \"Score\", \"frame\": N, \"entity\"?: id }." });
            var entity = Long(body, "entity") is { } e ? (int?)e : null;
            var question = new WhyQuestion(variable, frame, entity);
            if (why.Step(question) is not { } step)
                return Results.NotFound(new { error = $"Frame {frame} is not in the history ({runtime.Oldest}–{runtime.Head})." });
            return Results.Text(new JsonObject { ["step"] = StepJson(step) }.ToJsonString(), "application/json");
        });

        app.MapGet("/api/frames/{n:long}/state", (long n, string? names) =>
        {
            if (runtime.StateAt(n) is not { } snapshot)
                return Results.NotFound(new { error = $"The state at the end of frame {n} is not in the history." });
            var values = new JsonObject();
            foreach (var name in (names ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                values[name] = SnapshotJson.Value(snapshot, name);
            return Results.Text(new JsonObject { ["frame"] = n, ["values"] = values }.ToJsonString(), "application/json");
        });
    }

    // ------------------------------------------------------------------ instant detail and why steps as JSON

    /// <summary>Most happenings and invocations an instant's detail lists (the rest are counted).</summary>
    private const int DetailLimit = 400;

    /// <summary>
    /// One instant as the timeline's detail shows it (TRIGGERS_SPEC 7.5): deliveries, the world's writes, invocations grouped
    /// by trigger depth with the happenings they made, settled values with their contributions and conflicts, then output.
    /// </summary>
    public static JsonObject TraceJson(FrameTrace trace, FrameRecord? record)
    {
        var happenings = trace.Happenings;
        var byInvocation = happenings.Where(h => h.Invocation is not null).ToLookup(h => h.Invocation!.Value);
        var depths = trace.Invocations.Take(DetailLimit).GroupBy(i => i.Depth).OrderBy(g => g.Key).Select(g => (JsonNode)new JsonObject
        {
            ["depth"] = g.Key,
            ["invocations"] = new JsonArray(g.Select(i => (JsonNode)new JsonObject
            {
                ["index"] = i.Index,
                ["function"] = i.Function,
                ["order"] = i.Order,
                ["trigger"] = i.Trigger,
                ["variables"] = new JsonArray(i.Variables.Select(v => (JsonNode)v).ToArray()),
                ["entity"] = i.Entity,
                ["happening"] = i.Happening,
                ["writes"] = new JsonArray(byInvocation[i.Index].Take(32).Select(HappeningJson).ToArray()),
            }).ToArray()),
        }).ToArray();
        return new JsonObject
        {
            ["frame"] = trace.Frame,
            ["durationMs"] = Math.Round(trace.DurationMs, 3),
            ["input"] = record is null ? null : StateJson.ToNode(record.Input),
            ["hostEdits"] = record is null ? null : new JsonArray(record.HostEdits.Select(e => (JsonNode)e.GetType().Name.Replace("Edit", "")).ToArray()),
            ["delivered"] = new JsonArray(trace.Delivered.Take(DetailLimit).Select(p => (JsonNode)new JsonObject
            {
                ["variable"] = p.Variable, ["entity"] = p.Entity, ["writer"] = p.Writer, ["write"] = p.Write, ["change"] = p.Change,
                ["only"] = p.OnlyFunction, ["old"] = Values.Json(p.Old), ["new"] = Values.Json(p.New),
            }).ToArray()),
            ["world"] = new JsonArray(happenings.Where(h => h.Invocation is null).Take(DetailLimit).Select(HappeningJson).ToArray()),
            ["happenings"] = happenings.Count,
            ["invocationCount"] = trace.Invocations.Count,
            ["depths"] = new JsonArray(depths),
            ["settled"] = new JsonArray(trace.Settled.Take(DetailLimit).Select(s => (JsonNode)new JsonObject
            {
                ["variable"] = s.Variable,
                ["entity"] = s.Entity,
                ["start"] = Values.Json(s.Start),
                ["settled"] = Values.Json(s.Settled),
                ["changed"] = s.Changed,
                ["conflict"] = s.Conflict,
                ["contributions"] = new JsonArray(s.Contributions.Select(c => (JsonNode)new JsonObject
                {
                    ["function"] = c.Function, ["invocation"] = c.Invocation, ["kind"] = c.Kind, ["value"] = Values.Json(c.Value),
                }).ToArray()),
            }).ToArray()),
            ["settledCount"] = trace.Settled.Count,
            ["conflicts"] = new JsonArray(trace.Conflicts.Select(c => (JsonNode)c).ToArray()),
            ["outputMs"] = Math.Round(trace.SinkDurationMs, 3),
            ["spawned"] = trace.EndOfFrame.Spawned,
            ["destroyed"] = trace.EndOfFrame.Destroyed,
        };
    }

    private static JsonNode HappeningJson(Happening h) => new JsonObject
    {
        ["index"] = h.Index, ["writer"] = h.Writer, ["variable"] = h.Variable, ["entity"] = h.Entity,
        ["old"] = Values.Json(h.Old), ["new"] = Values.Json(h.New),
    };

    private static JsonObject? QuestionJson(WhyQuestion? q) => q is null ? null : new JsonObject
    {
        ["variable"] = q.Variable, ["frame"] = q.Frame, ["entity"] = q.Entity,
    };

    public static JsonObject StepJson(WhyStep step) => new()
    {
        ["id"] = step.Id,
        ["variable"] = step.Variable,
        ["entity"] = step.Entity,
        ["frame"] = step.Frame,
        ["by"] = new JsonObject { ["kind"] = step.By.Kind, ["name"] = step.By.Name },
        ["before"] = Values.Json(step.Before),
        ["after"] = Values.Json(step.After),
        ["conflict"] = step.Conflict,
        ["contributions"] = new JsonArray(step.Contributions.Select(c => (JsonNode)new JsonObject
        {
            ["function"] = c.Function,
            ["invocation"] = c.Invocation,
            ["kind"] = c.Kind,
            ["value"] = Values.Json(c.Value),
            ["trigger"] = new JsonObject
            {
                ["kind"] = c.Trigger.Kind,
                ["variables"] = new JsonArray(c.Trigger.Variables.Select(v => (JsonNode)v).ToArray()),
                ["description"] = c.Trigger.Description,
                ["why"] = QuestionJson(c.Trigger.Why),
            },
            ["lines"] = new JsonArray(c.Lines.Select(l => (JsonNode)new JsonObject
            {
                ["fragment"] = l.Fragment, ["line"] = l.Line, ["text"] = l.Text,
            }).ToArray()),
        }).ToArray()),
        ["reads"] = new JsonArray(step.Reads.Select(r => (JsonNode)new JsonObject
        {
            ["variable"] = r.Variable,
            ["entity"] = r.Entity,
            ["value"] = Values.Json(r.Value),
            ["why"] = QuestionJson(r.Why),
        }).ToArray()),
        ["summary"] = step.Summary,
    };

    /// <summary>The transport state every control reply and live message carries (H7).</summary>
    public static JsonObject Status(RippleRuntime runtime, HistoryInfo? history = null)
    {
        history ??= runtime.History() with { Frames = [] };
        return new JsonObject
        {
            ["mode"] = ModeName(history.Mode),
            ["cursor"] = history.Cursor,
            ["head"] = history.Head,
            ["oldest"] = history.Oldest,
            ["speed"] = history.Speed,
            ["loop"] = LoopJson(history.Loop),
            ["divergence"] = DivergenceJson(history.Divergence),
            ["endOfRecording"] = history.EndOfRecording,
            // Kept for older clients.
            ["paused"] = history.Mode == PlaybackMode.Paused,
            ["frame"] = runtime.FrameCount,
        };
    }

    public static string ModeName(PlaybackMode mode) => mode switch
    {
        PlaybackMode.Live => "live",
        PlaybackMode.Paused => "paused",
        PlaybackMode.Playback => "playback",
        _ => "loop",
    };

    public static JsonNode? LoopJson(LoopInfo? loop) => loop is null ? null : new JsonObject
    {
        ["from"] = loop.From,
        ["to"] = loop.To,
        ["iteration"] = loop.Iteration,
        ["iterationDivergence"] = DivergenceJson(loop.IterationDivergence),
    };

    public static JsonNode? DivergenceJson(Divergence? d) => d is null ? null : new JsonObject
    {
        ["frame"] = d.Frame,
        ["variables"] = new JsonArray(d.Variables.Select(v => (JsonNode)v).ToArray()),
        ["oneSided"] = new JsonArray(d.OneSided.Select(v => (JsonNode)v).ToArray()),
    };

    private static object Error(string message, RippleRuntime runtime)
    {
        var status = Status(runtime);
        status["error"] = message;
        return status;
    }

    private static string? Text(JsonNode? body, string name) =>
        body?[name] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;

    private static long? Long(JsonNode? body, string name)
    {
        if (body?[name] is not JsonValue v) return null;
        if (v.TryGetValue<long>(out var l)) return l;
        return v.TryGetValue<double>(out var d) ? (long)d : null;
    }

    private static double? Double(JsonNode? body, string name)
    {
        if (body?[name] is not JsonValue v) return null;
        if (v.TryGetValue<double>(out var d)) return d;
        return v.TryGetValue<long>(out var l) ? l : null;
    }
}

/// <summary>Values read from a history snapshot, in the same JSON shapes as the live <c>/api/values</c>.</summary>
public static class SnapshotJson
{
    public static JsonNode? Value(StateSnapshot snapshot, string name)
    {
        if (snapshot.Globals.FirstOrDefault(g => g.Name == name) is { } global) return StateJson.ToNode(global.Value);
        if (snapshot.Table(name) is { } table)
        {
            var obj = new JsonObject();
            foreach (var (id, value) in table.Live) obj[id.ToString()] = StateJson.ToNode(value);
            return obj;
        }
        return name switch
        {
            "Time" => snapshot.Time,
            "FrameCount" => snapshot.FrameCount,
            "ScreenWidth" => snapshot.ScreenWidth,
            "ScreenHeight" => snapshot.ScreenHeight,
            "Started" => snapshot.Started,
            "Clients" => StateJson.ToNode(snapshot.Keys.Clients),
            "Screen" => snapshot.Screen.Count,
            _ when name.StartsWith("Key", StringComparison.Ordinal) && Enum.TryParse<Ripple.Builtins.Key>(name[3..], out var key) => snapshot.Keys.Down(key),
            "Entities" => snapshot.Entities.Live.Length,
            _ => null,
        };
    }

    /// <summary>A small summary like the live aggregates: a global's value, a component's entity count.</summary>
    public static JsonNode? Aggregate(StateSnapshot snapshot, string name)
    {
        if (snapshot.Table(name) is { } table) return table.Live.Count;
        return Value(snapshot, name);
    }
}

/// <summary>Observed values as JSON: tables and event lists are capped, so a large table stays a small message.</summary>
public static class Values
{
    public const int MaxEntries = 16;

    public static JsonNode? Json(object? value)
    {
        switch (value)
        {
            case System.Collections.Immutable.ImmutableSortedDictionary<int, object?> table:
            {
                var entries = new JsonObject();
                foreach (var (id, v) in table.Take(MaxEntries)) entries[id.ToString()] = StateJson.ToNode(v);
                return new JsonObject { ["table"] = entries, ["count"] = table.Count };
            }
            case object?[] items:
                return new JsonObject
                {
                    ["items"] = new JsonArray(items.Take(MaxEntries).Select(StateJson.ToNode).ToArray()),
                    ["count"] = items.Length,
                };
            case int[] ids:
                return new JsonObject { ["entities"] = ids.Length };
            case EntitySnapshot entities:
                return new JsonObject { ["entities"] = entities.Live.Length };
            default:
                return StateJson.ToNode(value);
        }
    }
}
