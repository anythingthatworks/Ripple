using System.Net;
using System.Net.Http.Json;
using System.Net.WebSockets;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ripple.Builtins;
using Ripple.Editor;
using Ripple.Runtime;

namespace Ripple.Tests;

/// <summary>M7: the editor's HTTP and WebSocket API, against a running copy of the demo.</summary>
public sealed class EditorTests : IAsyncLifetime
{
    /// <summary>The per-frame movement reaction.</summary>
    private const string Move = "Move";

    private readonly DemoCopy _demo = new();
    private ProgramHost _host = null!;
    private EditorServer _server = null!;
    private HttpClient _http = null!;

    private RippleRuntime Runtime => _host.Runtime;

    public async Task InitializeAsync()
    {
        _host = ProgramHost.Load(_demo.Directory, new RuntimeOptions { RunSeed = 5 });
        _server = await EditorServer.StartAsync(_host, port: 0);
        _http = new HttpClient { BaseAddress = new Uri(_server.Url) };
        Runtime.Frames(5);
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _server.DisposeAsync();
        _host.Dispose();
        _demo.Dispose();
    }

    private async Task<JsonNode> GetJson(string path)
    {
        var response = await _http.GetAsync(path);
        Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode}");
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    [Fact]
    public async Task PageAndAssetsAreServed()
    {
        var html = await _http.GetStringAsync("/");
        Assert.Contains("dagre", html);
        Assert.DoesNotContain("cytoscape", html);
        Assert.Contains("app.js", html);
        var js = await _http.GetAsync("/app.js");
        Assert.Equal("text/javascript", js.Content.Headers.ContentType!.MediaType);
        Assert.Contains("/api/live", await js.Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync("/app.css")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/missing.js")).StatusCode);
    }

    [Fact]
    public async Task GraphEndpointReturnsTheAsteroidsGraph()
    {
        var graph = await GetJson("/api/graph");
        Assert.Equal(Path.GetFileName(_demo.Directory), graph["program"]!.GetValue<string>());
        var nodes = graph["nodes"]!.AsArray();
        Assert.Contains(nodes, n => n!["id"]!.GetValue<string>() == "Score" && n["kind"]!.GetValue<string>() == "variable");
        Assert.Contains(nodes, n => n!["id"]!.GetValue<string>() == Move && n["kind"]!.GetValue<string>() == "reaction" && n["perEntity"]!.GetValue<bool>()
            && n["label"]!.GetValue<string>() == "each frame, per Position, Velocity");
        Assert.Contains(graph["edges"]!.AsArray(), e =>
            e!["from"]!.GetValue<string>() == "DeltaTime" && e["to"]!.GetValue<string>() == Move && e["kind"]!.GetValue<string>() == "trigger" && e["mark"]!.GetValue<string>() == "write");
        Assert.Empty(graph["diagnostics"]!.AsArray());
        var order = graph["order"]!.AsArray().Select(o => o!.GetValue<string>()).ToList();
        Assert.Contains(Move, order);                         // reactions and definitions
        Assert.Contains("GameOver", order);
    }

    [Fact]
    public async Task EditingAFragmentHotReloadsTheGame()
    {
        var fragment = await GetJson($"/api/fragments/{Uri.EscapeDataString(Demo.ShipControl)}");
        var text = fragment["text"]!.GetValue<string>();
        Assert.Contains("const float Thrust = 250f;", text);
        Runtime.SetGlobal("Score", 42);

        var response = await _http.PutAsJsonAsync($"/api/fragments/{Uri.EscapeDataString(Demo.ShipControl)}", new { text = text.Replace("250f", "900f") });
        var result = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.True(result["success"]!.GetValue<bool>(), result.ToJsonString());
        Assert.Contains("900f", File.ReadAllText(_demo.Path(Demo.ShipControl)));

        Runtime.Frame();
        var ship = Runtime.TheShip();
        Runtime.WithoutGravity();
        Runtime.SetComponentJson("Velocity", ship, """{"X":0,"Y":0}""");
        Runtime.Frame(Key.Up);
        Assert.Equal(900f / 60f, Runtime.GetComponent<Vector2>("Velocity", ship).Length(), 3);
        Assert.Equal(42, Runtime.GetGlobal<int>("Score"));
    }

    [Fact]
    public async Task CompileErrorsAreReportedAndTheGameKeepsRunning()
    {
        var oldProgram = Runtime.Program;
        var response = await _http.PutAsJsonAsync($"/api/fragments/{Uri.EscapeDataString(Move)}", new { text = "void Move(Written<float> DeltaTime, ref Vector2 Position, in Vector2 Velocity)\n{\n    Position = Wrap(Position, ScreenWidth);\n}\n" });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
        Assert.False(result["success"]!.GetValue<bool>());
        var error = result["diagnostics"]!.AsArray().First(d => d!["severity"]!.GetValue<string>() == "error")!;
        Assert.Equal(Move, error["fragment"]!.GetValue<string>());
        Assert.Equal(3, error["line"]!.GetValue<int>());

        var graph = await GetJson("/api/graph");
        Assert.Contains(graph["diagnostics"]!.AsArray(), d => d!["fragment"]?.GetValue<string>() == Move);

        Runtime.Frames(3);
        Assert.Same(oldProgram, Runtime.Program);
    }

    [Fact]
    public async Task CreateAndDeleteFragments()
    {
        var created = await _http.PostAsJsonAsync("/api/fragments", new { name = "Combo", text = "int Combo = 0;\n" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Runtime.Frame();
        Assert.Equal(0, Runtime.GetGlobal<int>("Combo"));
        Assert.Contains((await GetJson("/api/graph"))["nodes"]!.AsArray(), n => n!["id"]!.GetValue<string>() == "Combo");

        Assert.Equal(HttpStatusCode.Conflict, (await _http.PostAsJsonAsync("/api/fragments", new { name = "Combo", text = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _http.PostAsJsonAsync("/api/fragments", new { name = "../evil", text = "" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _http.GetAsync("/api/fragments/a.b")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/fragments/Nope")).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await _http.DeleteAsync("/api/fragments/Combo")).StatusCode);
        Assert.False(File.Exists(_demo.Path("Combo")));
        Runtime.Frame();
        Assert.False(Runtime.State.Globals.ContainsKey("Combo"));
    }

    [Fact]
    public async Task LensEndpointsAreGoneButLensFilesAreTolerated()
    {
        var lensFile = Path.Combine(_demo.Directory, ".lenses.json");
        const string oldLenses = """[ { "name": "Scoring", "pinned": ["Score"] } ]""";
        File.WriteAllText(lensFile, oldLenses);

        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/lenses")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.PutAsync("/api/lenses", new StringContent("[]", Encoding.UTF8, "application/json"))).StatusCode);

        // A leftover lens file is neither a fragment nor touched.
        Assert.True(_host.Reload().Success);
        Assert.Equal(oldLenses, File.ReadAllText(lensFile));
    }

    [Fact]
    public async Task PageHasASingleClearButtonAndNoLensControls()
    {
        var html = await _http.GetStringAsync("/");
        var js = await _http.GetStringAsync("/app.js");
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(html, ">Clear<"));
        foreach (var gone in new[] { "Show all", "lens", "Lens", "Suggest", "id=\"all\"" })
            Assert.DoesNotContain(gone, html);
        foreach (var gone in new[] { "lens", "louvain", "showAll", "/api/lenses" })
            Assert.DoesNotContain(gone, js);
    }

    [Fact]
    public async Task ValuesEndpoint()
    {
        Runtime.SetGlobal("Score", 300);
        var values = await GetJson("/api/values?names=Score,Wave,Ship");
        Assert.Equal(300, values["values"]!["Score"]!.GetValue<int>());
        Assert.Equal(1, values["values"]!["Wave"]!.GetValue<int>());
        Assert.Single(values["values"]!["Ship"]!.AsObject());
    }

    [Fact]
    public async Task LiveSocketStreamsValuesRanListenersAndReloadNotices()
    {
        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri(_server.Url.Replace("http", "ws") + "/api/live"), CancellationToken.None);
        await socket.SendAsync(Encoding.UTF8.GetBytes("""{ "subscribe": ["Score", "Lives", "Position"] }"""), WebSocketMessageType.Text, true, CancellationToken.None);

        using var stop = new CancellationTokenSource();
        var game = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested)
            {
                Runtime.Frame();
                await Task.Delay(5);
            }
        });

        try
        {
            var live = await ReceiveUntil(socket, m => m["type"]!.GetValue<string>() == "live" && m["values"]!.AsObject().ContainsKey("Score"));
            Assert.Equal(0, live["values"]!["Score"]!.GetValue<int>());
            Assert.Equal(3, live["values"]!["Lives"]!.GetValue<int>());
            Assert.True(live["values"]!["Position"]!.AsObject().Count >= 1);
            var ran = live["ran"]!.AsArray().Select(r => r!.GetValue<string>()).ToList();
            Assert.Contains(Move, ran);
            Assert.NotNull(live["diagnostics"]);

            File.WriteAllText(_demo.Path("Bonus"), "int Bonus = 1;\n");
            _host.Reload();
            var notice = await ReceiveUntil(socket, m => m["type"]!.GetValue<string>() == "graphChanged");
            Assert.Equal(_host.Version, notice["version"]!.GetValue<int>());
        }
        finally
        {
            stop.Cancel();
            await game;
        }
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
    }

    private async Task<JsonNode> Control(string action, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var response = await _http.PostAsJsonAsync("/api/control", new { action });
        Assert.Equal(expected, response.StatusCode);
        return JsonNode.Parse(await response.Content.ReadAsStringAsync())!;
    }

    [Fact]
    public async Task ControlEndpointPausesStepsAndResumes()
    {
        Assert.False((await Control("step", HttpStatusCode.Conflict))["error"] is null);
        var paused = await Control("pause");
        Assert.True(paused["paused"]!.GetValue<bool>());
        var frame = Runtime.FrameCount;

        Assert.Null(Runtime.Advance(() => InputState.Empty));
        Assert.Equal(frame, Runtime.FrameCount);
        await Control("step");
        Assert.NotNull(Runtime.Advance(() => InputState.Empty));
        Assert.Null(Runtime.Advance(() => InputState.Empty));
        Assert.Equal(frame + 1, Runtime.FrameCount);

        Assert.False((await Control("resume"))["paused"]!.GetValue<bool>());
        Assert.NotNull(Runtime.Advance(() => InputState.Empty));
        Assert.Equal(HttpStatusCode.BadRequest, (await _http.PostAsJsonAsync("/api/control", new { action = "rewind" })).StatusCode);
    }

    private async Task<JsonNode> Post(string action, object? extra = null, HttpStatusCode expected = HttpStatusCode.OK)
    {
        var body = new Dictionary<string, object?> { ["action"] = action };
        if (extra is not null) foreach (var p in extra.GetType().GetProperties()) body[p.Name] = p.GetValue(extra);
        var response = await _http.PostAsJsonAsync("/api/control", body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(expected == response.StatusCode, $"{action}: {response.StatusCode} {text}");
        return JsonNode.Parse(text)!;
    }

    [Fact]
    public async Task HistoryControlsSeekStepBackAndReturnToTheHead()
    {
        Runtime.Frames(20);                                   // frames 0..24
        var history = await GetJson("/api/history");
        Assert.Equal("live", history["mode"]!.GetValue<string>());
        Assert.Equal(24, history["head"]!.GetValue<long>());
        Assert.Equal(24, history["cursor"]!.GetValue<long>());
        Assert.Equal(0, history["oldest"]!.GetValue<long>());
        Assert.Equal(25, history["frames"]!.AsArray().Count);
        Assert.False(history["frames"]![3]!["stale"]!.GetValue<bool>());

        var seek = await Post("seek", new { frame = 10 });
        Assert.Equal("paused", seek["mode"]!.GetValue<string>());
        Assert.Equal(10, seek["cursor"]!.GetValue<long>());
        Assert.Equal(24, seek["head"]!.GetValue<long>());
        Assert.Equal(9, (await Post("stepBack"))["cursor"]!.GetValue<long>());
        await Post("seek", new { frame = 999 }, HttpStatusCode.Conflict);

        var state = await GetJson("/api/frames/9/state?names=Score,Position,FrameCount");
        Assert.Equal(0, state["values"]!["Score"]!.GetValue<int>());
        Assert.True(state["values"]!["Position"]!.AsObject().Count >= 1);
        Assert.Equal(10, state["values"]!["FrameCount"]!.GetValue<long>());
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/frames/9999/state?names=Score")).StatusCode);

        Assert.Equal(0.25, (await Post("speed", new { scale = 0.25 }))["speed"]!.GetValue<double>());
        await Post("speed", new { scale = 0.3 }, HttpStatusCode.BadRequest);
        Assert.Equal("playback", (await Post("resume"))["mode"]!.GetValue<string>());
        var head = await Post("head");
        Assert.Equal("live", head["mode"]!.GetValue<string>());
        Assert.Equal(24, head["cursor"]!.GetValue<long>());
    }

    [Fact]
    public async Task TraceAndWhyRoutesExplainAnInstant()
    {
        Runtime.SetGlobal("Score", 30);                      // a host edit before frame 5
        Runtime.Frames(3);
        var trace = await GetJson("/api/frames/6/trace");
        var depths = trace["depths"]!.AsArray();
        var first = depths[0]!["invocations"]!.AsArray();
        var integrate = first.First(i => i!["function"]!.GetValue<string>() == Move)!;
        Assert.Equal("set", integrate["trigger"]!.GetValue<string>());
        Assert.Contains(integrate["writes"]!.AsArray(), w => w!["variable"]!.GetValue<string>() == "Position");
        Assert.Contains(trace["world"]!.AsArray(), h => h!["variable"]!.GetValue<string>() == "DeltaTime");
        Assert.Contains(trace["settled"]!.AsArray(), s => s!["variable"]!.GetValue<string>() == "Position"
            && s["contributions"]![0]!["function"]!.GetValue<string>() == Move);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/frames/9999/trace")).StatusCode);

        var why = (await PostJson("/api/why", new { variable = "Score", frame = 7 }))["step"]!;
        Assert.Equal("hostEdit", why["by"]!["kind"]!.GetValue<string>());
        Assert.Equal(5, why["frame"]!.GetValue<long>());
        Assert.Equal(30, why["after"]!.GetValue<int>());
        var rock = Runtime.EntitiesWith("AsteroidSize").First();   // asteroids move every frame
        var moved = (await PostJson("/api/why", new { variable = "Position", frame = 7, entity = rock.Id }))["step"]!;
        Assert.Equal("functions", moved["by"]!["kind"]!.GetValue<string>());
        var contribution = moved["contributions"]![0]!;
        Assert.Equal(Move, contribution["function"]!.GetValue<string>());
        Assert.Contains("DeltaTime", contribution["trigger"]!["description"]!.GetValue<string>());
        Assert.Contains(moved["reads"]!.AsArray(), r => r!["variable"]!.GetValue<string>() == "Velocity");
        Assert.Equal(HttpStatusCode.BadRequest, (await _http.PostAsJsonAsync("/api/why", new { frame = 3 })).StatusCode);

        var full = await GetJson("/api/frames/6");
        Assert.NotNull(full["depths"]);
    }

    private async Task<JsonNode> PostJson(string path, object body)
    {
        var response = await _http.PostAsJsonAsync(path, body);
        var text = await response.Content.ReadAsStringAsync();
        Assert.True(response.IsSuccessStatusCode, $"{path}: {response.StatusCode} {text}");
        return JsonNode.Parse(text)!;
    }

    [Fact]
    public async Task FrameEndpointsServeTheTraceBuffer()
    {
        var list = await GetJson("/api/frames");
        var frames = list["frames"]!.AsArray();
        Assert.Equal(5, frames.Count);
        Assert.Equal(4, frames[^1]!["frame"]!.GetValue<long>());
        Assert.True(frames[^1]!["durationMs"]!.GetValue<double>() > 0);

        var trace = await GetJson("/api/frames/0");
        Assert.Equal(0, trace["frame"]!.GetValue<long>());
        var listeners = trace["listeners"]!.AsArray();
        Assert.Contains(listeners, l => l!["name"]!.GetValue<string>() == Move && l["entities"] is not null);
        Assert.Contains(listeners, l => l!["name"]!.GetValue<string>() == "SpawnShip");
        Assert.Equal(1, trace["endOfFrame"]!["spawned"]!.GetValue<int>()); // the ship; the first wave comes a frame later (StartWave)
        Assert.NotEmpty(trace["depths"]!.AsArray());
        Assert.NotNull(trace["sinkDurationMs"]);

        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("/api/frames/99999")).StatusCode);
    }

    [Fact]
    public async Task LiveMessagesCarryActivityAndAggregates()
    {
        using var socket = new ClientWebSocket();
        await socket.ConnectAsync(new Uri(_server.Url.Replace("http", "ws") + "/api/live"), CancellationToken.None);
        using var stop = new CancellationTokenSource();
        var game = Task.Run(async () =>
        {
            while (!stop.IsCancellationRequested) { Runtime.Frame(); await Task.Delay(5); }
        });
        try
        {
            var live = await ReceiveUntil(socket, m => m["type"]!.GetValue<string>() == "live" && m["frames"]!.GetValue<int>() > 0);
            Assert.False(live["paused"]!.GetValue<bool>());
            Assert.True(live["runs"]![Move]!.GetValue<int>() > 0);
            Assert.True(live["durations"]![Move]!.GetValue<double>() >= 0);
            Assert.True(live["entities"]![Move]!.GetValue<int>() >= 1);
            Assert.True(live["changes"]![Move]!["Position"]!.GetValue<long>() >= 1);
            Assert.True(live["variableChanges"]!["Position"]!.GetValue<int>() >= 1);
            Assert.NotEmpty(live["frameDurations"]!.AsArray());
            var aggregates = live["aggregates"]!;
            Assert.Equal(0, aggregates["Score"]!.GetValue<int>());        // a global's value
            Assert.True(aggregates["Position"]!.GetValue<int>() >= 1);    // a component's entity count
            Assert.True(live["happenings"]!["DeltaTime"]!.GetValue<int>() >= 1);  // written every instant

            stop.Cancel();
            await game;
            Runtime.Pause();
            var paused = await ReceiveUntil(socket, m => m["type"]!.GetValue<string>() == "live" && m["paused"]!.GetValue<bool>() && m["frames"]!.GetValue<int>() == 0);
            Assert.Equal(0, paused["frames"]!.GetValue<int>());
            Assert.Equal(Runtime.FrameCount - 1, paused["frame"]!.GetValue<long>());
        }
        finally
        {
            stop.Cancel();
            await game;
        }
        await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, "done", CancellationToken.None);
    }

    private static async Task<JsonNode> ReceiveUntil(ClientWebSocket socket, Func<JsonNode, bool> predicate)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var buffer = new byte[256 * 1024];
        while (true)
        {
            using var message = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(buffer, timeout.Token);
                message.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);
            var node = JsonNode.Parse(message.ToArray())!;
            if (predicate(node)) return node;
        }
    }
}
