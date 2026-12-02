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

        // Inside a frame: the frame replayed with every helper call recorded. `invocation` ("DecideTick#3", "define Map")
        // keeps one run's calls; `entity` keeps the calls whose arguments mention it (an Entity, or a record whose Id is it),
        // with what they called and what called them.
        app.MapGet("/api/frames/{n:long}/calls", (long n, string? invocation, int? entity, int? limit) =>
        {
            var recording = runtime.RecordCalls(n);
            if (recording is null) return Results.NotFound(new { error = $"Frame {n} is not in the history, so it cannot be replayed." });
            var calls = invocation is null ? recording.Calls : recording.Calls.Where(c => c.Invocation == invocation).ToList();
            var related = false;
            if (entity is int e)
            {
                var marks = new[] { $"#{e},", $"#{e})", $"#{e} ", $"Id: {e},", $"Id: {e} }}" };
                var hit = calls.Where(c => marks.Any(m => c.Args.Contains(m, StringComparison.Ordinal) || c.Args == $"#{e}")).Select(c => c.Index).ToHashSet();
                if (hit.Count > 0)
                {
                    related = true;
                    var keep = new HashSet<int>(hit);
                    var byIndex = recording.Calls.ToDictionary(c => c.Index);
                    foreach (var c in calls) // descendants: calls whose ancestor is kept
                        if (c.Parent >= 0 && keep.Contains(c.Parent)) keep.Add(c.Index);
                    foreach (var i in hit.ToList()) // ancestors
                        for (var p = byIndex[i].Parent; p >= 0 && keep.Add(p); p = byIndex[p].Parent) { }
                    calls = calls.Where(c => keep.Contains(c.Index)).ToList();
                }
            }
            var max = Math.Clamp(limit ?? 3000, 1, 20000);
            var list = new JsonArray(calls.Take(max).Select(c => (JsonNode)new JsonObject
            {
                ["i"] = c.Index, ["parent"] = c.Parent, ["depth"] = c.Depth, ["fn"] = c.Function, ["args"] = c.Args, ["result"] = c.Result,
            }).ToArray());
            return Results.Text(new JsonObject
            {
                ["frame"] = n, ["invocation"] = invocation, ["entity"] = entity, ["related"] = related, ["total"] = calls.Count,
                ["truncated"] = recording.Truncated || calls.Count > max, ["calls"] = list,
            }.ToJsonString(), "application/json");
        });

        // The long history: a variable's changes (one entity's, with entity), oldest first, up to frame `before`.
        app.MapGet("/api/changes", (string name, int? entity, int? limit, long? before) =>
        {
            IReadOnlyList<Change> changes;
            long oldest;
            lock (runtime.Sync)
            {
                changes = runtime.Changes.Of(name, entity, Math.Clamp(limit ?? 200, 1, 2000), before);
                oldest = runtime.Changes.OldestFrame(name);
            }
            var list = new JsonArray(changes.Select(c => (JsonNode)new JsonObject
            {
                ["frame"] = c.Frame, ["entity"] = c.Entity, ["value"] = Values.Short(c.Value, entity), ["by"] = c.By,
            }).ToArray());
            return Results.Text(new JsonObject { ["name"] = name, ["entity"] = entity, ["oldest"] = oldest, ["changes"] = list }.ToJsonString(), "application/json");
        });

        // One entity: every per-entity variable it has, at the end of `frame` (default: now).
        app.MapGet("/api/entities/{id:int}", (int id, long? frame) =>
        {
            var components = new JsonArray();
            lock (runtime.Sync)
            {
                var snapshot = frame is long f ? runtime.StateAt(f) : null;
                foreach (var v in runtime.Analysis.Variables.Values.Where(v => v.PerEntity).OrderBy(v => v.Name, StringComparer.Ordinal))
                {
                    object? value;
                    bool has;
                    if (snapshot is not null)
                    {
                        var table = snapshot.Table(v.Name);
                        has = table is not null && table.Live.TryGetValue(id, out value);
                        value = has ? table!.Live[id] : null;
                    }
                    else
                    {
                        has = runtime.State.Tables.TryGetValue(v.Name, out var slot) && slot.Table.Live.ContainsKey(id);
                        value = has ? slot!.Table.Live[id] : null;
                    }
                    if (!has) continue;
                    components.Add(new JsonObject
                    {
                        ["name"] = v.Name, ["type"] = v.TypeName, ["defined"] = v.IsDefined,
                        ["world"] = v.World switch { Ripple.Core.WorldRole.Input => "input", Ripple.Core.WorldRole.Output => "output", _ => null },
                        ["value"] = Values.Short(value, id),
                    });
                }
            }
            return Results.Text(new JsonObject { ["id"] = id, ["frame"] = frame, ["live"] = runtime.Entities.IsLive(id), ["components"] = components }.ToJsonString(), "application/json");
        });

        // Live entities (those with `component`, if given), each with a short label from its name-like values.
        app.MapGet("/api/entities", (string? component, int? limit) =>
        {
            var items = new JsonArray();
            lock (runtime.Sync)
            {
                var ids = component is not null && runtime.State.Tables.TryGetValue(component, out var only)
                    ? only.Table.Live.Keys.ToList()
                    : runtime.State.Tables.Values.SelectMany(t => t.Table.Live.Keys).Distinct().Order().ToList();
                foreach (var id in ids.Take(Math.Clamp(limit ?? 500, 1, 5000)))
                    items.Add(new JsonObject { ["id"] = id, ["label"] = EntityLabel(runtime, id) });
            }
            return Results.Text(new JsonObject { ["component"] = component, ["entities"] = items }.ToJsonString(), "application/json");
        });
    }

    private static readonly string[] NameLike = ["Name", "Kind", "Type", "Unit", "Role", "Side", "Team", "Label"];

    /// <summary>
    /// A few words that tell entities apart: the values of components named like Name, Kind, Type, Unit, Side (or else the
    /// first scalar components), e.g. "Unit Inf · Side 1".
    /// </summary>
    private static string EntityLabel(RippleRuntime runtime, int id)
    {
        var scalars = new List<(string Name, string Value)>();
        foreach (var (name, slot) in runtime.State.Tables.OrderBy(t => t.Key, StringComparer.Ordinal))
        {
            if (!slot.Table.Live.TryGetValue(id, out var v) || v is null) continue;
            if (v is string or bool or Enum || v.GetType().IsPrimitive) scalars.Add((name, Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) ?? ""));
        }
        var picked = scalars.Where(s => NameLike.Any(n => s.Name.Equals(n, StringComparison.OrdinalIgnoreCase) || s.Name.EndsWith(n, StringComparison.Ordinal)))
            .OrderBy(s => Array.FindIndex(NameLike, n => s.Name.EndsWith(n, StringComparison.OrdinalIgnoreCase))).Take(3).ToList();
        if (picked.Count == 0) picked = scalars.Take(2).ToList();
        return string.Join(" · ", picked.Select(s => $"{s.Name} {s.Value}"));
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
        ["before"] = Values.Short(step.Before, step.Entity),
        ["after"] = Values.Short(step.After, step.Entity),
        ["conflict"] = step.Conflict,
        ["contributions"] = new JsonArray(step.Contributions.Select(c => (JsonNode)new JsonObject
        {
            ["function"] = c.Function,
            ["invocation"] = c.Invocation,
            ["kind"] = c.Kind,
            ["value"] = Values.Short(c.Value, step.Entity),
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
            ["value"] = Values.Short(r.Value, step.Entity),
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
            ["watch"] = runtime.LastWatchHit is { } hit ? new JsonObject { ["name"] = hit.Name, ["frame"] = hit.Frame } : null,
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

    /// <summary>
    /// A value for the why view, small enough to read: when the question is about one entity, a collection of records keeps only
    /// the record whose Id (or Entity) is that entity; other arrays keep their first items and say how many there were; nesting
    /// stops after a few levels.
    /// </summary>
    public static JsonNode? Short(object? value, int? entity) => Trim(Json(value), entity, 0);

    private static JsonNode? Trim(JsonNode? node, int? entity, int depth)
    {
        switch (node)
        {
            case JsonArray a:
            {
                if (entity is int e && a.Count > 1 && a.All(x => x is JsonObject))
                {
                    var mine = a.Where(x => IdOf((JsonObject)x!) == e).ToList();
                    if (mine.Count > 0)
                        return new JsonObject { ["of"] = a.Count, ["entity"] = e, ["item"] = Trim(mine[0]!.DeepClone(), entity, depth + 1) };
                }
                if (depth >= 3) return $"[{a.Count} items]";
                var keep = depth == 0 ? 12 : 6;
                var r = new JsonArray(a.Take(keep).Select(x => Trim(x?.DeepClone(), entity, depth + 1)).ToArray());
                if (a.Count > keep) r.Add($"… {a.Count - keep} more ({a.Count} items)");
                return r;
            }
            case JsonObject o:
            {
                if (depth >= 4) return "{…}";
                var r = new JsonObject();
                foreach (var (k, v) in o) r[k] = Trim(v?.DeepClone(), entity, depth + 1);
                return r;
            }
            default:
                return node;
        }
    }

    private static int? IdOf(JsonObject o) =>
        (o.TryGetPropertyValue("Id", out var id) || o.TryGetPropertyValue("Entity", out id)) && id is JsonValue v && v.TryGetValue<int>(out var n) ? n : null;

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
