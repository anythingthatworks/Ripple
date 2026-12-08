using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Ripple.Core;
using Ripple.Editor;
using Ripple.Language;
using Ripple.Runtime;

namespace Ripple.Tests;

/// <summary>The editor's code intelligence routes (CODE_EDITING_SPEC C3), against a running copy of the demo.</summary>
public sealed class EditorLanguageTests : IAsyncLifetime
{
    /// <summary>The demo's reaction to hits (it adds to Score).</summary>
    private const string Hits = "ScoreAndSplit";
    private const string Move = "Move";

    private readonly DemoCopy _demo = new();
    private ProgramHost _host = null!;
    private EditorServer _server = null!;
    private HttpClient _http = null!;

    public async Task InitializeAsync()
    {
        _host = ProgramHost.Load(_demo.Directory, new RuntimeOptions { RunSeed = 5 });
        _server = await EditorServer.StartAsync(_host, port: 0);
        _http = new HttpClient { BaseAddress = new Uri(_server.Url) };
        _host.Runtime.Frames(30);
    }

    public async Task DisposeAsync()
    {
        _http.Dispose();
        await _server.DisposeAsync();
        _host.Dispose();
        _demo.Dispose();
    }

    private string Text(string fragment) => File.ReadAllText(_demo.Path(fragment));

    private async Task<(HttpStatusCode Status, JsonObject Body)> Post(string route, object body)
    {
        HttpResponseMessage response = await _http.PostAsJsonAsync($"/api/lang/{route}", body);
        string text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? new JsonObject() : JsonNode.Parse(text)!.AsObject());
    }

    private static object At(string fragment, string text, string marker, int into = 0, object? extra = null)
    {
        LangRequest request = Lang.On(fragment, text, marker, into);
        Dictionary<string, object?> body = new Dictionary<string, object?>
        {
            ["fragment"] = fragment, ["text"] = text, ["version"] = 7, ["line"] = request.Line, ["column"] = request.Column,
        };
        if (extra is not null)
            foreach (PropertyInfo p in extra.GetType().GetProperties()) body[p.Name] = p.GetValue(extra);
        return body;
    }

    private string Snapshot() => string.Join("|", Directory.GetFiles(_demo.Directory).Order()
        .Select(f => Path.GetFileName(f) + ":" + Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(f)))));

    [Fact]
    public async Task EveryRouteAnswersWithItsShapeAndEchoesTheVersion()
    {
        string score = Text(Hits);
        (string Route, object Body, string Key)[] routes = new (string Route, object Body, string Key)[]
        {
            ("completion", At(Hits, score, "Score +=", 3), "items"),
            ("signature", At(Hits, score, "Points(", 7), "signatures"),
            ("hover", At(Hits, score, "Score +=", 2), "contents"),
            ("check", At(Hits, score, "Score"), "graphDelta"),
            ("definition", At(Hits, score, "Points(", 2), "locations"),
            ("references", At(Hits, score, "Score +=", 2), "references"),
            ("tokens", At(Hits, score, "Score"), "data"),
            ("rename/prepare", At(Hits, score, "Score +=", 2), "placeholder"),
            ("rename", At(Hits, score, "Score +=", 2, new { newName = "Tally" }), "edits"),
            ("codeActions", At(Hits, score, "Score", 0, new { range = new LangRangeDto(1, 1, 5, 1) }), "actions"),
            ("format", At(Hits, score, "Score"), "edits"),
        };
        foreach ((string? route, object? body, string? key) in routes)
        {
            (HttpStatusCode status, JsonObject? json) = await Post(route, body);
            Assert.True(status == HttpStatusCode.OK, $"{route}: {status} {json}");
            Assert.True(json.ContainsKey(key), $"{route} has no '{key}': {json}");
            Assert.Equal(7, json["version"]!.GetValue<int>());
            Assert.Equal(_host.Version, json["programVersion"]!.GetValue<int>());
        }

        (HttpStatusCode _, JsonObject? completion) = await Post("completion", At(Hits, score, "Score +=", 3));
        JsonNode item = completion["items"]!.AsArray().FirstOrDefault(i => i!["label"]!.GetValue<string>() == "Score")
            ?? throw new Xunit.Sdk.XunitException("no Score in: " + string.Join(",", completion["items"]!.AsArray().Select(i => i!["label"]!.GetValue<string>())));
        Assert.Equal("global", item["rippleKind"]!.GetValue<string>());
        (HttpStatusCode _, JsonObject? resolved) = await Post("completion/resolve", new { id = item["id"]!.GetValue<string>() });
        Assert.Contains("Score", resolved["documentation"]!.GetValue<string>());

        (HttpStatusCode _, JsonObject? tokens) = await Post("tokens", At(Hits, score, "Score"));
        Assert.Contains("globalVariable", tokens["legend"]!["tokenTypes"]!.AsArray().Select(t => t!.GetValue<string>()));
    }

    [Fact]
    public async Task BadNamesAre400AndUnknownFragments404()
    {
        (HttpStatusCode bad, JsonObject _) = await Post("hover", new { fragment = "../x", text = "", line = 1, column = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, bad);
        (HttpStatusCode missing, JsonObject _) = await Post("hover", new { fragment = "Nope", text = "", line = 1, column = 1 });
        Assert.Equal(HttpStatusCode.NotFound, missing);
        (HttpStatusCode route, JsonObject _) = await Post("nonsense", new { fragment = Hits, text = "", line = 1, column = 1 });
        Assert.Equal(HttpStatusCode.NotFound, route);
    }

    [Fact]
    public async Task LanguageRequestsNeverReloadOrWriteAFile()
    {
        int version = _host.Version;
        string files = Snapshot();
        string cycle = Text("Collisions");
        foreach (string? route in new[] { "completion", "signature", "hover", "check", "definition", "references", "tokens", "rename/prepare", "codeActions", "format" })
        {
            (HttpStatusCode status, JsonObject _) = await Post(route, At("Collisions", cycle, "Position", 2, new { range = new LangRangeDto(1, 1, 30, 1) }));
            Assert.Equal(HttpStatusCode.OK, status);
        }
        (HttpStatusCode _, JsonObject? preview) = await Post("rename", At("Collisions", cycle, "rocks", 1, new { newName = "stones" }));
        Assert.NotEmpty(preview["edits"]!.AsArray());
        Assert.Equal(version, _host.Version);
        Assert.Equal(files, Snapshot());
    }

    [Fact]
    public async Task HoversCarryLiveStateAndExecutionOrder()
    {
        (HttpStatusCode _, JsonObject? score) = await Post("hover", At(Hits, Text(Hits), "Score +=", 2));
        string text = string.Join("\n", score["contents"]!.AsArray().Select(c => c!.GetValue<string>()));
        Assert.Contains("int", text);
        Assert.Contains("value `0`", text);
        // Reactions are listed by their names and link to their files.
        Assert.Contains("written by: [Restart](ripple:/Restart.cs) (set), [ScoreAndSplit](ripple:/ScoreAndSplit.cs) (add)", text); // reactions by name (D101)
        Assert.Contains("defines: [ScoreText](ripple:/ScoreText.cs)", text);

        (HttpStatusCode _, JsonObject? move) = await Post("hover", At(Move, Text(Move), "Move(", 1));
        string description = string.Join("\n", move["contents"]!.AsArray().Select(c => c!.GetValue<string>()));
        Assert.Contains("**reaction** · **Move** · each frame, per Position, Velocity", description);
        Assert.Contains("Runs on every write to DeltaTime, for every entity with Position, Velocity", description);
        Assert.Matches(@"runs \d+(st|nd|rd|th) of \d+", description);
        Assert.Contains("[BlackHoles](ripple:/BlackHoles.cs)", description);
        Assert.Contains("writes: [Position](ripple:/Position.cs), [Velocity](ripple:/Velocity.cs)", description);
        Assert.Contains("runs/s", description);
        Assert.DoesNotContain(description, c => c >= '一' && c <= '鿿');           // no internal names

        (HttpStatusCode _, JsonObject? gameOver) = await Post("hover", At("CanFire", Text("CanFire"), "GameOver", 2));
        string defined = string.Join("\n", gameOver["contents"]!.AsArray().Select(c => c!.GetValue<string>()));
        Assert.Contains("**defined** `bool`", defined);
        Assert.Contains("defined in: [GameOver](ripple:/GameOver.cs)", defined);
        Assert.Contains("from: [Lives](ripple:/Lives.cs)", defined);

        (HttpStatusCode _, JsonObject? trigger) = await Post("hover", At("StartWave", Text("StartWave"), "FieldClear)", 2));
        Assert.Contains("runs at the start of the next frame when FieldClear changes", string.Join("\n", trigger["contents"]!.AsArray().Select(c => c!.GetValue<string>())));

        _host.Runtime.Pause();
        (HttpStatusCode _, JsonObject? paused) = await Post("hover", At(Hits, Text(Hits), "Score +=", 2));
        Assert.Contains("paused at frame", string.Join("\n", paused["contents"]!.AsArray().Select(c => c!.GetValue<string>())));
    }

    [Fact]
    public async Task AFeedbackLoopInTheBufferIsReportedWithoutTouchingDiskOrReloading()
    {
        int version = _host.Version;
        string files = Snapshot();
        // Losing a life whenever a ship is missing: Lives → GameOver → ShipMissing → this reaction → Lives.
        string looped = Text("SpawnShip").Replace("    Entity ship = Spawn();", "    Lives -= 1;\n    Entity ship = Spawn();");
        (HttpStatusCode _, JsonObject? check) = await Post("check", At("SpawnShip", looped, "Lives"));
        Assert.Contains(check["diagnostics"]!.AsArray().Concat(check["otherDiagnostics"]?.AsArray() ?? []), d => d!["code"]!.GetValue<string>() == Codes.TriggerLoop);
        JsonArray cycles = check["graphDelta"]!["newCycles"]!.AsArray();
        List<string> cycle = Assert.Single(cycles)!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        Assert.Equal(["GameOver", "Lives", "ShipMissing", "SpawnShip"], cycle.Distinct().Order(StringComparer.Ordinal)); // a definition is both a step and its variable
        Assert.Equal(version, _host.Version);
        Assert.Equal(files, Snapshot());
    }

    [Fact]
    public async Task RenamingScoreDuringARunKeepsItsValueAndRenamesTheFile()
    {
        _host.Runtime.SetGlobal("Score", 77);
        (HttpStatusCode status, JsonObject? result) = await Post("rename", At(Hits, Text(Hits), "Score +=", 2, new { newName = "Tally", apply = true }));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Null(result["error"]);
        Assert.True(result["reload"]!["success"]!.GetValue<bool>(), result.ToJsonString());
        _host.Runtime.Frame();                                   // the swap happens at the frame boundary

        Assert.Equal(77, _host.Runtime.GetGlobal<int>("Tally"));
        Assert.True(File.Exists(_demo.Path("Tally")));
        Assert.False(File.Exists(_demo.Path("Score")));
        Assert.Equal("int Tally = 0;", Text("Tally").Trim());
        Assert.Contains("Tally += Points(hit.Size);", Text(Hits));
        Assert.Contains("{Tally}", Text("ScoreText"));           // a definition reading it
        Assert.Empty(Directory.GetFiles(_demo.Directory, ".*"));  // no temporary files left behind
        Assert.False(_host.LatestAnalysis.HasErrors);
    }

    [Fact]
    public async Task RenamingAComponentRenamesTheParametersThatTakeIt()
    {
        (HttpStatusCode _, JsonObject? result) = await Post("rename", At("Velocity", Text("Velocity"), "Velocity", 2, new { newName = "Speed", apply = true }));
        Assert.Null(result["error"]);
        Assert.True(result["reload"]!["success"]!.GetValue<bool>(), result.ToJsonString());
        // Files are named after reactions, not keys, so they stay; the parameters follow.
        Assert.Contains("ref Vector2 Speed", Text("Move"));
        Assert.Contains("ref Vector2 Speed", Text("ShipControl"));
        Assert.False(_host.LatestAnalysis.HasErrors, string.Join("\n", _host.LatestAnalysis.Diagnostics));
    }

    [Fact]
    public async Task RenamingADefinedVariableRenamesItsDefinitionAndItsReaders()
    {
        (HttpStatusCode _, JsonObject? result) = await Post("rename", At("FireBullets", Text("FireBullets"), "CanFire)", 2, new { newName = "Firing", apply = true }));
        Assert.Null(result["error"]);
        Assert.True(result["reload"]!["success"]!.GetValue<bool>(), result.ToJsonString());
        Assert.Contains("bool Firing => KeySpace && !GameOver;", Text("Firing"));
        Assert.Contains("void FireBullets(bool Firing)", Text("FireBullets")); // the reaction keeps its name and file
        Assert.False(File.Exists(_demo.Path("CanFire")));
        Assert.False(_host.LatestAnalysis.HasErrors, string.Join("\n", _host.LatestAnalysis.Diagnostics));
    }

    [Theory]
    [InlineData("Lives", "already declared")]
    [InlineData("Time", "reserved")]
    [InlineData("2Fast", "not a C# identifier")]
    public async Task CollidingAndReservedRenamesAreRefusedWithNothingWritten(string newName, string reason)
    {
        int version = _host.Version;
        string files = Snapshot();
        (HttpStatusCode status, JsonObject? result) = await Post("rename", At(Hits, Text(Hits), "Score +=", 2, new { newName, apply = true }));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains(reason, result["error"]!.GetValue<string>());
        Assert.Equal(version, _host.Version);
        Assert.Equal(files, Snapshot());
    }

    [Fact]
    public async Task BuiltinsCannotBeRenamed()
    {
        (HttpStatusCode _, JsonObject? prepare) = await Post("rename/prepare", At(Move, Text(Move), "DeltaTime", 2));
        Assert.Contains("built in", prepare["error"]!.GetValue<string>());
    }

    private sealed record LangRangeDto(int Line, int Column, int EndLine, int EndColumn);
}
