using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using Ripple.Core;
using Ripple.Editor;
using Ripple.Runtime;

namespace Ripple.Tests;

/// <summary>The editor's code intelligence routes (CODE_EDITING_SPEC C3), against a running copy of the demo.</summary>
public sealed class EditorLanguageTests : IAsyncLifetime
{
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
        var response = await _http.PostAsJsonAsync($"/api/lang/{route}", body);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? new JsonObject() : JsonNode.Parse(text)!.AsObject());
    }

    private static object At(string fragment, string text, string marker, int into = 0, object? extra = null)
    {
        var request = Lang.On(fragment, text, marker, into);
        var body = new Dictionary<string, object?>
        {
            ["fragment"] = fragment, ["text"] = text, ["version"] = 7, ["line"] = request.Line, ["column"] = request.Column,
        };
        if (extra is not null)
            foreach (var p in extra.GetType().GetProperties()) body[p.Name] = p.GetValue(extra);
        return body;
    }

    private string Snapshot() => string.Join("|", Directory.GetFiles(_demo.Directory).Order()
        .Select(f => Path.GetFileName(f) + ":" + Convert.ToHexString(SHA1.HashData(File.ReadAllBytes(f)))));

    [Fact]
    public async Task EveryRouteAnswersWithItsShapeAndEchoesTheVersion()
    {
        var score = Text("ScoreOnHit");
        var routes = new (string Route, object Body, string Key)[]
        {
            ("completion", At("ScoreOnHit", score, "Score +=", 3), "items"),
            ("signature", At("ScoreOnHit", score, "Points(", 7), "signatures"),
            ("hover", At("ScoreOnHit", score, "Score +=", 2), "contents"),
            ("check", At("ScoreOnHit", score, "Score"), "graphDelta"),
            ("definition", At("ScoreOnHit", score, "Points(", 2), "locations"),
            ("references", At("ScoreOnHit", score, "Score +=", 2), "references"),
            ("tokens", At("ScoreOnHit", score, "Score"), "data"),
            ("rename/prepare", At("ScoreOnHit", score, "Score +=", 2), "placeholder"),
            ("rename", At("ScoreOnHit", score, "Score +=", 2, new { newName = "Tally" }), "edits"),
            ("codeActions", At("ScoreOnHit", score, "Score", 0, new { range = new LangRangeDto(1, 1, 5, 1) }), "actions"),
            ("format", At("ScoreOnHit", score, "Score"), "edits"),
        };
        foreach (var (route, body, key) in routes)
        {
            var (status, json) = await Post(route, body);
            Assert.True(status == HttpStatusCode.OK, $"{route}: {status} {json}");
            Assert.True(json.ContainsKey(key), $"{route} has no '{key}': {json}");
            Assert.Equal(7, json["version"]!.GetValue<int>());
            Assert.Equal(_host.Version, json["programVersion"]!.GetValue<int>());
        }

        var (_, completion) = await Post("completion", At("ScoreOnHit", score, "Score +=", 3));
        var item = completion["items"]!.AsArray().FirstOrDefault(i => i!["label"]!.GetValue<string>() == "Score")
            ?? throw new Xunit.Sdk.XunitException("no Score in: " + string.Join(",", completion["items"]!.AsArray().Select(i => i!["label"]!.GetValue<string>())));
        Assert.Equal("global", item["rippleKind"]!.GetValue<string>());
        var (_, resolved) = await Post("completion/resolve", new { id = item["id"]!.GetValue<string>() });
        Assert.Contains("Score", resolved["documentation"]!.GetValue<string>());

        var (_, tokens) = await Post("tokens", At("ScoreOnHit", score, "Score"));
        Assert.Contains("globalVariable", tokens["legend"]!["tokenTypes"]!.AsArray().Select(t => t!.GetValue<string>()));
    }

    [Fact]
    public async Task BadNamesAre400AndUnknownFragments404()
    {
        var (bad, _) = await Post("hover", new { fragment = "../x", text = "", line = 1, column = 1 });
        Assert.Equal(HttpStatusCode.BadRequest, bad);
        var (missing, _) = await Post("hover", new { fragment = "Nope", text = "", line = 1, column = 1 });
        Assert.Equal(HttpStatusCode.NotFound, missing);
        var (route, _) = await Post("nonsense", new { fragment = "ScoreOnHit", text = "", line = 1, column = 1 });
        Assert.Equal(HttpStatusCode.NotFound, route);
    }

    [Fact]
    public async Task LanguageRequestsNeverReloadOrWriteAFile()
    {
        var version = _host.Version;
        var files = Snapshot();
        var cycle = Text("AsteroidBounce").Replace("Previous(Position)", "Position");
        foreach (var route in new[] { "completion", "signature", "hover", "check", "definition", "references", "tokens", "rename/prepare", "codeActions", "format" })
        {
            var (status, _) = await Post(route, At("AsteroidBounce", cycle, "Position", 2, new { range = new LangRangeDto(1, 1, 30, 1) }));
            Assert.Equal(HttpStatusCode.OK, status);
        }
        var (_, preview) = await Post("rename", At("AsteroidBounce", cycle, "rocks", 1, new { newName = "stones" }));
        Assert.NotEmpty(preview["edits"]!.AsArray());
        Assert.Equal(version, _host.Version);
        Assert.Equal(files, Snapshot());
    }

    [Fact]
    public async Task HoversCarryLiveStateAndExecutionOrder()
    {
        var (_, score) = await Post("hover", At("ScoreOnHit", Text("ScoreOnHit"), "Score +=", 2));
        var text = string.Join("\n", score["contents"]!.AsArray().Select(c => c!.GetValue<string>()));
        Assert.Contains("int", text);
        Assert.Contains("value `0`", text);
        Assert.Contains("written by: [Restart](ripple:/Restart.cs) (set), [ScoreOnHit](ripple:/ScoreOnHit.cs) (add)", text);
        Assert.Contains("runs when it changes: [BuildHud](ripple:/BuildHud.cs)", text);

        var (_, integrate) = await Post("hover", At("Integrate", Text("Integrate"), "Integrate", 2));
        var description = string.Join("\n", integrate["contents"]!.AsArray().Select(c => c!.GetValue<string>()));
        Assert.Contains("per-entity function", description);
        Assert.Contains("Runs on every write to DeltaTime", description);
        Assert.Matches(@"runs \d+(st|nd|rd|th) of \d+", description);
        Assert.Contains("reads: [Position](ripple:/Position.cs), [ScreenHeight](ripple:/ScreenHeight.cs), [ScreenWidth](ripple:/ScreenWidth.cs), [Velocity](ripple:/Velocity.cs)", description);
        Assert.Contains("writes: [Position](ripple:/Position.cs)", description);
        Assert.Contains("runs/s", description);

        _host.Runtime.Pause();
        var (_, paused) = await Post("hover", At("ScoreOnHit", Text("ScoreOnHit"), "Score +=", 2));
        Assert.Contains("paused at frame", string.Join("\n", paused["contents"]!.AsArray().Select(c => c!.GetValue<string>())));
    }

    [Fact]
    public async Task AFeedbackLoopInTheBufferIsReportedWithoutTouchingDiskOrReloading()
    {
        var version = _host.Version;
        var files = Snapshot();
        var (_, check) = await Post("check", At("Restart", Text("Restart").Replace("bool KeyEnter)", "bool KeyEnter, bool GameOver)"), "Score"));
        Assert.Contains(check["diagnostics"]!.AsArray(), d => d!["code"]!.GetValue<string>() == Codes.DeferredTrigger);
        var cycles = check["graphDelta"]!["newCycles"]!.AsArray();
        var cycle = Assert.Single(cycles)!.AsArray().Select(n => n!.GetValue<string>()).ToList();
        Assert.Equal(["Restart", "Lives", "UpdateGameOver", "GameOver"], cycle);
        Assert.Equal(version, _host.Version);
        Assert.Equal(files, Snapshot());
    }

    [Fact]
    public async Task RenamingScoreDuringARunKeepsItsValueAndRenamesTheFile()
    {
        _host.Runtime.SetGlobal("Score", 77);
        var (status, result) = await Post("rename", At("ScoreOnHit", Text("ScoreOnHit"), "Score +=", 2, new { newName = "Tally", apply = true }));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Null(result["error"]);
        Assert.True(result["reload"]!["success"]!.GetValue<bool>(), result.ToJsonString());
        _host.Runtime.Frame();                                   // the swap happens at the frame boundary

        Assert.Equal(77, _host.Runtime.GetGlobal<int>("Tally"));
        Assert.True(File.Exists(_demo.Path("Tally")));
        Assert.False(File.Exists(_demo.Path("Score")));
        Assert.Equal("int Tally = 0;", Text("Tally").Trim());
        Assert.Contains("Tally += Points(Hit.Value.Size);", Text("ScoreOnHit"));
        Assert.Contains("void BuildHud(int Tally,", Text("BuildHud")); // its trigger parameter is renamed with it
        Assert.Contains("{Tally}", Text("BuildHud"));
        Assert.Empty(Directory.GetFiles(_demo.Directory, ".*"));  // no temporary files left behind
        Assert.False(_host.LatestAnalysis.HasErrors);
    }

    [Fact]
    public async Task RenamingAComponentRenamesTheParametersThatTakeIt()
    {
        var (_, result) = await Post("rename", At("Velocity", Text("Velocity"), "Velocity", 2, new { newName = "Speed", apply = true }));
        Assert.Null(result["error"]);
        Assert.True(result["reload"]!["success"]!.GetValue<bool>(), result.ToJsonString());
        Assert.Contains("in Vector2 Speed", Text("Integrate"));
        Assert.Contains("ref Vector2 Speed", Text("Gravity"));
        Assert.False(_host.LatestAnalysis.HasErrors, string.Join("\n", _host.LatestAnalysis.Diagnostics));
    }

    [Theory]
    [InlineData("Lives", "already declared")]
    [InlineData("Time", "reserved")]
    [InlineData("2Fast", "not a C# identifier")]
    public async Task CollidingAndReservedRenamesAreRefusedWithNothingWritten(string newName, string reason)
    {
        var version = _host.Version;
        var files = Snapshot();
        var (status, result) = await Post("rename", At("ScoreOnHit", Text("ScoreOnHit"), "Score +=", 2, new { newName, apply = true }));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains(reason, result["error"]!.GetValue<string>());
        Assert.Equal(version, _host.Version);
        Assert.Equal(files, Snapshot());
    }

    [Fact]
    public async Task BuiltinsCannotBeRenamed()
    {
        var (_, prepare) = await Post("rename/prepare", At("Integrate", Text("Integrate"), "DeltaTime", 2));
        Assert.Contains("built in", prepare["error"]!.GetValue<string>());
    }

    private sealed record LangRangeDto(int Line, int Column, int EndLine, int EndColumn);
}
