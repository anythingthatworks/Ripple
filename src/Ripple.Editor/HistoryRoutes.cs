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

        app.MapPost("/api/frames/{n:long}/replay", (long n) =>
        {
            if (runtime.ReplayFrame(n) is not { } replay)
                return Results.NotFound(new { error = $"Frame {n} is not in the history (or was recorded before a change behind it)." });
            return Results.Text(ReplayJson(replay, runtime).ToJsonString(), "application/json");
        });

        var why = new WhyChain(runtime);
        app.MapPost("/api/why", async (HttpRequest request) =>
        {
            JsonNode? body;
            try { body = await JsonNode.ParseAsync(request.Body); }
            catch (JsonException) { body = null; }
            if (Text(body, "variable") is not { } variable || Long(body, "frame") is not { } frame)
                return Results.BadRequest(new { error = "Expected { \"variable\": \"Score\", \"frame\": N, \"entity\"?: id, \"beforeOrder\"?: k }." });
            var entity = Long(body, "entity") is { } e ? (int?)e : null;
            var beforeOrder = Long(body, "beforeOrder") is { } o ? (int?)o : null;
            var question = new WhyQuestion(variable, frame, entity, beforeOrder);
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

    // ------------------------------------------------------------------ sandbox replays and why steps as JSON

    public static JsonObject ReplayJson(SandboxReplay replay, RippleRuntime runtime)
    {
        var analysis = runtime.Analysis;
        return new JsonObject
        {
            ["frame"] = replay.Frame,
            ["codeVersion"] = replay.CodeVersion,
            ["durationMs"] = Math.Round(replay.DurationMs, 3),
            ["input"] = StateJson.ToNode(replay.Input),
            ["hostEdits"] = new JsonArray(replay.HostEdits.Select(e => (JsonNode)e.GetType().Name.Replace("Edit", "")).ToArray()),
            ["payloads"] = Payloads(replay.Payloads, replay.EventCounts),
            ["steps"] = new JsonArray(replay.Listeners.Select(run => (JsonNode)new JsonObject
            {
                ["listener"] = run.Listener,
                ["order"] = run.Order,
                ["perEntity"] = run.PerEntity,
                ["entities"] = run.Entities is null ? null : new JsonObject
                {
                    ["count"] = run.Entities.Count,
                    ["ids"] = new JsonArray(run.Entities.Take(FrameObserverLimit).Select(i => (JsonNode)i).ToArray()),
                },
                ["reads"] = new JsonArray(run.Reads.Select(r => Read(r.Key, r.Value, false))
                    .Concat(run.PreviousReads.Select(r => Read(r.Key, r.Value, true))).ToArray()),
                ["writes"] = new JsonArray(run.Writes.Select(w => (JsonNode)WriteJson(w)).ToArray()),
                // Where each written variable is written (a ref parameter: the body lines that assign it).
                ["lines"] = new JsonArray((analysis.Listeners.TryGetValue(run.Listener, out var l) ? l.Writes.ToList() : [])
                    .SelectMany(v => SourceSites.Writes(l!, v).Select(s => (Variable: v, Site: s)))
                    .Select(x => (JsonNode)new JsonObject
                    {
                        ["variable"] = x.Variable, ["fragment"] = x.Site.Fragment, ["line"] = x.Site.Line, ["text"] = x.Site.Text,
                    }).ToArray()),
            }).ToArray()),
        };

        static JsonNode Read(string name, object? value, bool previous) =>
            new JsonObject { ["variable"] = name, ["previous"] = previous, ["value"] = Values.Json(value) };
    }

    private const int FrameObserverLimit = 64;

    private static JsonObject WriteJson(VariableWrite w) => new()
    {
        ["variable"] = w.Variable,
        ["kind"] = w.Kind,
        ["changed"] = w.Changed,
        ["before"] = w.Kind == "global" ? Values.Json(w.Before) : null,
        ["after"] = w.Kind == "global" ? Values.Json(w.After) : null,
        ["changes"] = new JsonArray(w.Changes.Select(c => (JsonNode)new JsonObject
        {
            ["entity"] = c.Entity,
            ["before"] = c.Existed ? Values.Json(c.Before) : null,
            ["after"] = c.Exists ? Values.Json(c.After) : null,
            ["existed"] = c.Existed,
            ["exists"] = c.Exists,
        }).ToArray()),
        ["more"] = w.MoreChanges,
        ["emitted"] = new JsonArray(w.Emitted.Select(p => StateJson.ToNode(p)).ToArray()),
        ["moreEmitted"] = w.MoreEmitted,
        ["spawned"] = new JsonArray(w.Spawned.Select(i => (JsonNode)i).ToArray()),
        ["destroyed"] = new JsonArray(w.Destroyed.Select(i => (JsonNode)i).ToArray()),
    };

    public static JsonObject Payloads(IReadOnlyDictionary<string, IReadOnlyList<object?>>? payloads, IReadOnlyDictionary<string, int> counts)
    {
        var result = new JsonObject();
        foreach (var (name, items) in payloads ?? new Dictionary<string, IReadOnlyList<object?>>())
            result[name] = new JsonObject
            {
                ["items"] = new JsonArray(items.Select(p => StateJson.ToNode(p)).ToArray()),
                ["count"] = counts.GetValueOrDefault(name, items.Count),
            };
        return result;
    }

    public static JsonObject StepJson(WhyStep step) => new()
    {
        ["id"] = step.Id,
        ["variable"] = step.Variable,
        ["entity"] = step.Entity,
        ["frame"] = step.Frame,
        ["order"] = step.Order,
        ["by"] = new JsonObject { ["kind"] = step.By.Kind, ["name"] = step.By.Name },
        ["before"] = Values.Json(step.Before),
        ["after"] = Values.Json(step.After),
        ["lines"] = new JsonArray(step.Lines.Select(l => (JsonNode)new JsonObject
        {
            ["fragment"] = l.Fragment, ["line"] = l.Line, ["text"] = l.Text,
        }).ToArray()),
        ["reads"] = new JsonArray(step.Reads.Select(r => (JsonNode)new JsonObject
        {
            ["variable"] = r.Variable,
            ["entity"] = r.Entity,
            ["value"] = Values.Json(r.Value),
            ["previous"] = r.Previous,
            ["why"] = r.Why is { } q ? new JsonObject
            {
                ["variable"] = q.Variable, ["frame"] = q.Frame, ["entity"] = q.Entity, ["beforeOrder"] = q.BeforeOrder,
            } : null,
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
        if (snapshot.Events.Any(e => e.Name == name)) return new JsonArray(); // events are empty at frame boundaries
        return name switch
        {
            "Time" => snapshot.Time,
            "FrameCount" => snapshot.FrameCount,
            "ScreenWidth" => snapshot.ScreenWidth,
            "ScreenHeight" => snapshot.ScreenHeight,
            "Keys" => StateJson.ToNode(snapshot.Keys),
            "Entities" => snapshot.Entities.Live.Length,
            _ => null,
        };
    }

    /// <summary>A small summary like the live aggregates: a global's value, a component's entity count.</summary>
    public static JsonNode? Aggregate(StateSnapshot snapshot, string name)
    {
        if (snapshot.Table(name) is { } table) return table.Live.Count;
        if (snapshot.Events.Any(e => e.Name == name)) return 0;
        if (name == "Keys") return new JsonArray(snapshot.Keys.DownKeys.Order().Select(k => (JsonNode)k.ToString()).ToArray());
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
