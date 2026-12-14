using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ripple.Core;
using Ripple.Runtime;

namespace Ripple.Editor;

/// <summary>
/// One WebSocket client of <c>/api/live</c>. About ten times a second the server sends what happened since the
/// previous message: which functions ran (and how long they took), which variables each function wrote, how often each variable was written, the
/// frame durations, an aggregate for every variable, the subscribed values, and the diagnostics. A
/// <c>graphChanged</c> notice follows every reload. The client sends <c>{ "subscribe": ["Score", ...] }</c> to
/// receive full values for specific variables.
/// </summary>
/// <summary>
/// What ran in one frame, for frame-accurate activity in the editor: reactions, (reaction, variable) writes with how many
/// there were (assignment lines flow at that rate, D104), happenings per variable and changed variables.
/// </summary>
internal sealed record FrameActivity(long Frame, string[] Ran, string[] Writes, Dictionary<string, int> Happenings, string[] Changed,
    Dictionary<string, long> WriteCounts);

internal sealed class LiveSession(ProgramHost host, WebSocket socket, EditorSelection selection)
{
    private static readonly JsonSerializerOptions JsonOptions = new() { PropertyNamingPolicy = JsonNamingPolicy.CamelCase };

    /// <summary>Activity accumulated between two messages. Guarded by <see cref="_gate"/>.</summary>
    private sealed class Window
    {
        public readonly Dictionary<string, int> Runs = new(StringComparer.Ordinal);
        public readonly Dictionary<string, double> DurationMs = new(StringComparer.Ordinal);
        public readonly Dictionary<string, Dictionary<string, long>> Changes = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> VariableChanges = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> Happenings = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> Entities = new(StringComparer.Ordinal);
        public readonly List<FrameSummary> FrameDurations = [];
        /// <summary>Per frame: which listeners ran and which (listener, variable) writes changed something.</summary>
        public readonly List<FrameActivity> Timeline = [];
        public long Frame = -1;
    }

    private readonly object _gate = new();
    private readonly HashSet<string> _subscribed = new(StringComparer.Ordinal);
    private Window _window = new();

    public async Task RunAsync(CancellationToken cancellation)
    {
        using CancellationTokenSource cts = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        host.Runtime.FrameCompleted += OnFrame;
        try
        {
            Task receive = ReceiveLoop(cts.Token);
            Task send = SendLoop(cts.Token);
            await Task.WhenAny(receive, send);
            await cts.CancelAsync();
            try { await Task.WhenAll(receive, send); } catch (OperationCanceledException) { } catch (WebSocketException) { }
        }
        finally
        {
            host.Runtime.FrameCompleted -= OnFrame;
        }

        if (socket.State is WebSocketState.Open or WebSocketState.CloseReceived)
        {
            try { await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "bye", CancellationToken.None); }
            catch (WebSocketException) { }
        }
    }

    /// <summary>Runs on the game thread under the runtime lock, so it only copies counts.</summary>
    private void OnFrame(FrameReport report)
    {
        lock (_gate)
        {
            Window w = _window;
            w.Frame = report.Frame;
            foreach (string v in report.Changed) w.VariableChanges[v] = w.VariableChanges.GetValueOrDefault(v) + 1;
            if (report.Trace is not { } trace)
            {
                foreach (string name in report.Ran) w.Runs[name] = w.Runs.GetValueOrDefault(name) + 1;
                return;
            }

            w.FrameDurations.Add(new FrameSummary(trace.Frame, trace.DurationMs));
            Dictionary<string, int> happenings = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (Happening h in trace.Happenings) happenings[h.Variable] = happenings.GetValueOrDefault(h.Variable) + 1;
            foreach ((string? name, int count) in happenings) w.Happenings[name] = w.Happenings.GetValueOrDefault(name) + count;
            w.Timeline.Add(new FrameActivity(trace.Frame,
                trace.Listeners.Select(r => r.Name).ToArray(),
                trace.Listeners.SelectMany(r => r.Changed.Keys.Select(v => $"{r.Name}|{v}")).ToArray(),
                happenings, trace.ChangedVariables.ToArray(),
                trace.Listeners.SelectMany(r => r.Changed.Select(c => KeyValuePair.Create($"{r.Name}|{c.Key}", c.Value))).ToDictionary(StringComparer.Ordinal)));
            foreach (ListenerRun run in trace.Listeners)
            {
                w.Runs[run.Name] = w.Runs.GetValueOrDefault(run.Name) + 1;
                w.DurationMs[run.Name] = w.DurationMs.GetValueOrDefault(run.Name) + run.DurationMs;
                if (run.Entities is { } n) w.Entities[run.Name] = n;
                if (run.Changed.Count == 0) continue;
                if (!w.Changes.TryGetValue(run.Name, out Dictionary<string, long>? changes)) w.Changes[run.Name] = changes = new(StringComparer.Ordinal);
                foreach ((string? variable, long count) in run.Changed) changes[variable] = changes.GetValueOrDefault(variable) + count;
            }
        }
    }

    private async Task ReceiveLoop(CancellationToken cancellation)
    {
        byte[] buffer = new byte[16 * 1024];
        MemoryStream message = new MemoryStream();
        while (!cancellation.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            WebSocketReceiveResult result = await socket.ReceiveAsync(buffer, cancellation);
            if (result.MessageType == WebSocketMessageType.Close) return;
            message.Write(buffer, 0, result.Count);
            if (!result.EndOfMessage) continue;

            try
            {
                JsonNode? json = JsonNode.Parse(message.ToArray());
                if (json?["subscribe"] is JsonArray names)
                {
                    lock (_gate)
                    {
                        _subscribed.Clear();
                        foreach (JsonNode? n in names) if (n?.GetValue<string>() is { } s) _subscribed.Add(s);
                    }
                }
            }
            catch (Exception ex) when (ex is JsonException or InvalidOperationException) { /* ignore malformed client messages */ }
            message.SetLength(0);
        }
    }

    private async Task SendLoop(CancellationToken cancellation)
    {
        int lastVersion = host.Version;
        JsonObject hello = HistoryRoutes.Status(host.Runtime);
        hello["type"] = "hello";
        hello["version"] = host.Version;
        await Send(hello, cancellation);
        while (!cancellation.IsCancellationRequested && socket.State == WebSocketState.Open)
        {
            await Task.Delay(100, cancellation);

            if (host.Version != lastVersion)
            {
                lastVersion = host.Version;
                await Send(new JsonObject { ["type"] = "graphChanged", ["version"] = lastVersion }, cancellation);
            }

            Window w;
            string[] subscribed;
            lock (_gate)
            {
                w = _window;
                _window = new Window();
                subscribed = _subscribed.ToArray();
            }
            await Send(BuildMessage(w, subscribed), cancellation);
        }
    }

    private JsonObject BuildMessage(Window w, string[] subscribed)
    {
        RippleRuntime runtime = host.Runtime;

        JsonObject values = new JsonObject();
        foreach (string name in subscribed) values[name] = runtime.VariableJson(name);

        JsonObject aggregates = new JsonObject();
        foreach (GraphNode? node in host.LatestAnalysis.Graph.Nodes.Where(n => NodeKinds.IsVariable(n.Kind)))
            aggregates[node.Id] = Aggregate(node.Id);

        JsonObject durations = new JsonObject();
        foreach ((string? name, double total) in w.DurationMs) durations[name] = total / Math.Max(1, w.Runs.GetValueOrDefault(name));

        JsonObject message = new JsonObject
        {
            ["type"] = "live",
            ["paused"] = runtime.Paused,
            // The latest completed frame (or the next frame to run if nothing ran since the last message).
            ["frame"] = w.Frame >= 0 ? w.Frame : runtime.FrameCount - 1,
            ["frames"] = w.FrameDurations.Count,
            ["runs"] = ToNode(w.Runs),
            ["durations"] = durations,
            ["changes"] = ToNode(w.Changes),
            ["variableChanges"] = ToNode(w.VariableChanges),
            ["happenings"] = ToNode(w.Happenings),
            ["entities"] = ToNode(w.Entities),
            ["frameDurations"] = ToNode(w.FrameDurations),
            // Frame by frame, so the editor can pulse each pathway once per frame it fired.
            ["timeline"] = ToNode(w.Timeline),
            ["aggregates"] = aggregates,
            ["values"] = values,
            // Kept for older clients: the listeners that ran, by name.
            ["ran"] = new JsonArray(w.Runs.Keys.Order(StringComparer.Ordinal).Select(r => (JsonNode)r).ToArray()),
            ["changed"] = new JsonArray(w.VariableChanges.Keys.Order(StringComparer.Ordinal).Select(c => (JsonNode)c).ToArray()),
            ["diagnostics"] = ToNode(host.AllDiagnostics.Select(DiagnosticDto.From)),
        };
        // What a host last picked (POST /api/select): pages inspect it when the seq is new.
        (long selSeq, int selEntity) = selection.Current;
        if (selSeq > 0) message["selection"] = new JsonObject { ["seq"] = selSeq, ["entity"] = selEntity };
        // The transport (HISTORY_SPEC H7): mode, cursor, head, speed, loop and divergence.
        foreach ((string? key, JsonNode? value) in HistoryRoutes.Status(runtime))
            if (key is not ("paused" or "frame")) message[key] = value?.DeepClone();
        return message;
    }

    /// <summary>What was last sent for each variable: the value it was made from, its short form, and when a new one may be made.</summary>
    private readonly Dictionary<string, (object? From, string? Json, long NextAt)> _aggregates = new(StringComparer.Ordinal);

    /// <summary>
    /// A small live summary of a variable (a long list: its first items and its count). Values are immutable, so they are turned into JSON outside the runtime's lock,
    /// only when they are not the one sent last, and those that take long to turn at most about a twentieth of the time: a page open on a big program must not slow it down.
    /// </summary>
    private JsonNode? Aggregate(string name)
    {
        object? value = host.Runtime.AggregateValue(name);
        if (value is null or string or bool or int or long or float or double) return StateJson.ToNode(value);
        if (_aggregates.TryGetValue(name, out (object? From, string? Json, long NextAt) last) && (ReferenceEquals(last.From, value) || Environment.TickCount64 < last.NextAt))
            return last.Json is null ? null : JsonNode.Parse(last.Json);
        long began = System.Diagnostics.Stopwatch.GetTimestamp();
        JsonNode? node;
        if (value is System.Collections.ICollection and not System.Collections.IDictionary && Count(value) is > 16 and int count)
        {
            JsonArray items = [];
            foreach (object? item in (System.Collections.IEnumerable)value)
            {
                items.Add(Values.Short(item, null));
                if (items.Count == 6) break;
            }
            node = new JsonObject { ["items"] = items, ["count"] = count };
        }
        else node = Values.Short(value, null);
        double ms = System.Diagnostics.Stopwatch.GetElapsedTime(began).TotalMilliseconds;
        _aggregates[name] = (value, node?.ToJsonString(), Environment.TickCount64 + (long)(ms * 20));
        return node;

        static int Count(object v)
        {
            try { return ((System.Collections.ICollection)v).Count; }
            catch (InvalidOperationException) { return 0; } // a default ImmutableArray
        }
    }

    private static JsonNode? ToNode<T>(T value) => JsonSerializer.SerializeToNode(value, JsonOptions);

    private Task Send(JsonNode message, CancellationToken cancellation) =>
        socket.SendAsync(Encoding.UTF8.GetBytes(message.ToJsonString()), WebSocketMessageType.Text, true, cancellation);
}
