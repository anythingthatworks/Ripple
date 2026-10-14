using System.Numerics;
using Ripple.Builtins;
using Ripple.Compiler;
using Ripple.Core;
using Ripple.Runtime;

namespace Ripple.Tests;

/// <summary>Locates and runs the Asteroids demo.</summary>
public static class Demo
{
    public static string Directory { get; } = FindDemo();

    private static string FindDemo([System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "")
    {
        // Look above the test binaries first, then above this source file (for builds with a custom OutDir).
        foreach (var start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(sourceFile) ?? "" })
        {
            for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, "demo", "asteroids");
                if (System.IO.Directory.Exists(candidate)) return candidate;
            }
        }
        throw new DirectoryNotFoundException("demo/asteroids not found above the test directory.");
    }

    public static Dictionary<string, string> Fragments() =>
        System.IO.Directory.GetFiles(Directory, "*.cs").ToDictionary(p => Path.GetFileNameWithoutExtension(p)!, File.ReadAllText);

    public static ProgramAnalysis Analyze() => Analyzer.Analyze(ProgramSource.FromDirectory(Directory));

    public static RippleRuntime Start(long seed = 1)
    {
        var result = ProgramCompiler.Compile(ProgramSource.FromDirectory(Directory));
        Assert.True(result.Success, string.Join("\n", result.Diagnostics));
        return new RippleRuntime(result.Program!, new RuntimeOptions { RunSeed = seed, ThrowOnListenerError = true });
    }

    public static Entity TheShip(this RippleRuntime rt) => Assert.Single(rt.EntitiesWith("Ship"));

    /// <summary>Where a new ship appears (right of the black hole, facing up), and a point straight ahead of it.</summary>
    public static readonly Vector2 ShipSpawn = new(600, 300);
    public static readonly Vector2 AheadOfShip = new(600, 150);

    /// <summary>The black hole's center on the demo's 800 x 600 screen.</summary>
    public static readonly Vector2 BlackHole = new(400, 300);

    /// <summary>Turns the black hole's gravity off, for tests about controls, shooting and crashing.</summary>
    public static void WithoutGravity(this RippleRuntime rt) => rt.SetGlobal("BlackHoleMass", 0f);

    public static Vector2 PositionOf(this RippleRuntime rt, Entity e) => rt.GetComponent<Vector2>("Position", e);

    public static void ClearAsteroids(this RippleRuntime rt)
    {
        foreach (var e in rt.EntitiesWith("AsteroidSize")) rt.DestroyNow(e);
    }

    public static Entity PlaceAsteroid(this RippleRuntime rt, Vector2 position, string size = "Large", float radius = 40) =>
        rt.SpawnNow(new Dictionary<string, string>
        {
            ["Position"] = $$"""{"X":{{position.X}},"Y":{{position.Y}}}""",
            ["Velocity"] = """{"X":0,"Y":0}""",
            ["Rotation"] = "0",
            ["Radius"] = radius.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["AsteroidSize"] = $"\"{size}\"",
        });

    public static List<string> AsteroidSizes(this RippleRuntime rt) =>
        rt.EntitiesWith("AsteroidSize").Select(e => rt.GetComponent("AsteroidSize", e)!.ToString()!).ToList();
}

/// <summary>F3: the Asteroids demo on functions and variables, verified headlessly with scripted input.</summary>
public class DemoTests
{
    [Fact]
    public void GraphShowsTriggersWritesAndTheWorld()
    {
        var a = Demo.Analyze();
        a.AssertClean();
        var g = a.Graph;
        GraphNode Node(string id) => g.Node(id) ?? throw new Xunit.Sdk.XunitException($"no node {id}");

        // Two node kinds; components and the world are badges.
        foreach (var v in new[] { "Score", "Lives", "Wave", "GameOver", "Hud" })
        {
            Assert.Equal(NodeKinds.Variable, Node(v).Kind);
            Assert.Null(Node(v).Component);
        }
        foreach (var c in new[] { "Position", "Velocity", "Rotation", "Radius", "Lifetime", "AsteroidSize", "Ship", "Bullet", "Hit", "Crash" })
            Assert.True(Node(c).Component, c);
        foreach (var i in new[] { "DeltaTime", "Time", "KeySpace", "KeyEnter", "ScreenWidth" }) Assert.Equal("input", Node(i).World);
        Assert.Equal("output", Node("Screen").World);
        foreach (var f in new[] { "Integrate", "ExpireBullets", "Gravity", "DrawShip" })
        {
            Assert.Equal(NodeKinds.Function, Node(f).Kind);
            Assert.True(Node(f).PerEntity, f);
        }

        // Per-frame logic triggers on every write of DeltaTime; Integrate and WrapScreen are one function.
        Assert.True(a.HasEdge("DeltaTime", "Integrate", EdgeKinds.OnSet));
        Assert.Null(g.Node("WrapScreen"));
        a.AssertEdges("Integrate", reads: ["Position", "ScreenHeight", "ScreenWidth", "Velocity"], writes: ["Position"]);
        Assert.Equal("set", Edge(a, "Integrate", "Position").Mark);

        // Keys trigger on change.
        Assert.True(a.HasEdge("KeySpace", "FireBullets", EdgeKinds.OnChange));
        Assert.True(a.HasEdge("KeyEnter", "Restart", EdgeKinds.OnChange));

        // Hits are a component written by the collision and listened to on set; the score adds and the HUD reacts on change.
        Assert.Equal("set", Edge(a, "BulletHits", "Hit").Mark);
        Assert.True(a.HasEdge("Hit", "ScoreOnHit", EdgeKinds.OnSet));
        Assert.True(a.HasEdge("Hit", "SplitAsteroids", EdgeKinds.OnSet));
        Assert.Equal("add", Edge(a, "ScoreOnHit", "Score").Mark);
        Assert.Equal("set", Edge(a, "Restart", "Score").Mark);
        Assert.True(a.HasEdge("Score", "BuildHud", EdgeKinds.OnChange));
        Assert.True(a.HasEdge("Lives", "BuildHud", EdgeKinds.OnChange));
        Assert.True(a.HasEdge("Lives", "UpdateGameOver", EdgeKinds.OnChange));
        Assert.True(a.HasEdge("Crash", "LoseLife", EdgeKinds.OnSet));
        Assert.Equal("add", Edge(a, "LoseLife", "Lives").Mark);

        // Recoil adds to the ship's velocity; bullets are only initialized.
        Assert.Equal("add", Edge(a, "FireBullets", "Velocity").Mark);
        Assert.True(a.HasEdge("FireBullets", "Bullet", EdgeKinds.SpawnInit));

        // Reads never order anything: AsteroidBounce reads Position, which Integrate writes, and there is no cycle.
        Assert.True(a.HasEdge("Position", "AsteroidBounce", EdgeKinds.Read));
        Assert.True(a.HasEdge("AsteroidBounce", "Velocity", EdgeKinds.Write));
        Assert.DoesNotContain(g.Edges, e => e.Deferred == true);
        Assert.DoesNotContain(g.Nodes, n => n.Conflict == true);

        // Drawing adds to the screen.
        foreach (var d in new[] { "DrawShip", "DrawAsteroids", "DrawBullets", "DrawHud", "DrawGameOver", "DrawBlackHole" })
            Assert.Equal("add", Edge(a, d, "Screen").Mark);

        // Pure helpers are not in the graph.
        foreach (var h in new[] { "Wrap", "CirclesOverlap", "ShipVertices" })
        {
            Assert.Null(g.Node(h));
            Assert.True(a.Helpers.ContainsKey(h));
        }
    }

    private static GraphEdge Edge(ProgramAnalysis a, string from, string to) =>
        a.Graph.Edges.Single(e => e.From == from && e.To == to && e.Kind == EdgeKinds.Write);

    [Fact]
    public void TheDemoHasNoPreviousAndNoOrderingComments()
    {
        foreach (var (name, text) in Demo.Fragments())
        {
            Assert.DoesNotContain("Previous", text);
            Assert.DoesNotContain("cycle", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Keys.", text);
            Assert.DoesNotContain("Event<", text);
        }
    }

    [Fact]
    public void ScriptedPlayHasNoSetConflicts()
    {
        using var rt = Demo.Start(7);
        var script = InputScript.Parse(PlayScript);
        for (var i = 0; i < 600; i++)
        {
            var report = rt.RunFrame(script.StateFor(rt.FrameCount));
            Assert.Empty(report.Trace!.Conflicts);
        }
        Assert.DoesNotContain(rt.RuntimeDiagnostics, d => d.Code == Codes.SetConflictAtRuntime);
    }

    [Fact]
    public void TheScreenIsDrawnEveryFrameAndTheHudOnlyWhenItChanges()
    {
        using var rt = Demo.Start();
        var first = rt.Frame();
        Assert.Contains("BuildHud", first.Ran);   // everything is new in the first instant
        Assert.Empty(rt.Screen.Value);            // nothing is live yet: the ship and asteroids appear at its end
        rt.Frame();
        Assert.True(rt.Screen.Value.Count > 0);
        var hud = rt.GetGlobal<DrawList>("Hud");
        Assert.Contains(hud, c => c is TextCommand { Text: "WAVE 1" } || c is TextCommand { Text: "WAVE 0" });

        var later = rt.Frame();
        Assert.DoesNotContain("BuildHud", later.Ran);
        Assert.Contains("DrawHud", later.Ran);
        Assert.Contains(rt.Screen.Value, c => c is TextCommand { Text: "0" }); // the score, drawn from Hud
    }

    [Fact]
    public void HoldingUpMovesTheShipAndItWrapsAtTheEdge()
    {
        using var rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frame();
        var ship = rt.TheShip();
        var start = rt.PositionOf(ship);
        Assert.Equal(Demo.ShipSpawn, start);

        for (var i = 0; i < 60; i++) rt.Frame(Key.Up);
        var moved = rt.PositionOf(ship);
        Assert.True(start.Y - moved.Y > 50, $"ship should have moved up, but went from {start} to {moved}");
        Assert.Equal(start.X, moved.X, 1);                  // facing straight up
        Assert.True(rt.GetComponent<Vector2>("Velocity", ship).Y < -100);

        // Keep thrusting until the ship crosses the top edge and reappears at the bottom.
        var wrapped = false;
        var previousY = moved.Y;
        for (var i = 0; i < 120 && !wrapped; i++)
        {
            rt.Frame(Key.Up);
            var y = rt.PositionOf(ship).Y;
            wrapped = y > previousY + 300;
            previousY = y;
        }
        Assert.True(wrapped, "ship should wrap from the top edge to the bottom");
        Assert.True(previousY > 500);
        Assert.Equal(3, rt.GetGlobal<int>("Lives")); // still invulnerable: no crash on the way
    }

    [Fact]
    public void ShipWrapsHorizontally()
    {
        using var rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frame();
        var ship = rt.TheShip();
        rt.SetComponentJson("Position", ship, """{"X":798,"Y":300}""");
        rt.SetComponentJson("Velocity", ship, """{"X":300,"Y":0}""");
        rt.Frames(3);
        Assert.InRange(rt.PositionOf(ship).X, 0, 20);
    }

    [Fact]
    public void FiringAtAPlacedAsteroidScoresAndSplitsIt()
    {
        using var rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frame();
        rt.ClearAsteroids();
        rt.PlaceAsteroid(Demo.AheadOfShip);
        rt.Frame();
        Assert.Equal(["Large"], rt.AsteroidSizes());

        rt.Frame(Key.Space);
        var frames = 0;
        while (rt.GetGlobal<int>("Score") == 0 && frames++ < 60) rt.Frame();
        Assert.Equal(20, rt.GetGlobal<int>("Score"));
        Assert.Empty(rt.EntitiesWith("Bullet"));             // the bullet was used up

        // The pieces are spawned in the hit frame and are already live afterwards.
        Assert.Equal(["Medium", "Medium"], rt.AsteroidSizes());
        Assert.Equal(1, rt.GetGlobal<int>("Wave"));          // splitting did not count as clearing the wave
    }

    [Fact]
    public void SmallAsteroidsAreDestroyedWithoutSplitting()
    {
        using var rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frame();
        rt.ClearAsteroids();
        rt.PlaceAsteroid(Demo.AheadOfShip, "Small", 12);
        rt.PlaceAsteroid(new Vector2(100, 100), "Large");    // keeps the wave going
        rt.Frame(Key.Space);
        rt.Frames(40);
        Assert.Equal(100, rt.GetGlobal<int>("Score"));
        Assert.Equal(["Large"], rt.AsteroidSizes());
    }

    [Fact]
    public void BulletsExpire()
    {
        using var rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frame();
        rt.ClearAsteroids();
        rt.PlaceAsteroid(new Vector2(60, 560));              // out of the line of fire
        rt.Frame(Key.Space);
        rt.Frame();
        Assert.Single(rt.EntitiesWith("Bullet"));
        rt.Frames(70);                                       // lifetime is 1.1 s
        Assert.Empty(rt.EntitiesWith("Bullet"));
    }

    [Fact]
    public void ClearingTheWaveStartsALargerOne()
    {
        using var rt = Demo.Start();
        rt.Frame();
        Assert.Equal(1, rt.GetGlobal<int>("Wave"));
        Assert.Equal(4, rt.EntitiesWith("AsteroidSize").Count);
        rt.ClearAsteroids();
        rt.Frames(2);
        Assert.Equal(2, rt.GetGlobal<int>("Wave"));
        Assert.Equal(5, rt.EntitiesWith("AsteroidSize").Count);
    }

    [Fact]
    public void CrashingCostsLivesUntilGameOverAndEnterRestarts()
    {
        using var rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frame();
        rt.SetGlobal("Score", 120);
        rt.ClearAsteroids();
        rt.PlaceAsteroid(Demo.ShipSpawn);                    // right on top of the ship's spawn point

        for (var expectedLives = 2; expectedLives >= 0; expectedLives--)
        {
            // Wait for a ship, end its invulnerability, and let it hit the asteroid.
            var waited = 0;
            while (rt.EntitiesWith("Ship").Count == 0 && waited++ < 10) rt.Frame();
            var ship = rt.TheShip();
            rt.SetComponentJson("Ship", ship, """{"Invulnerable":0}""");
            rt.Frame();
            Assert.Equal(expectedLives, rt.GetGlobal<int>("Lives"));
            Assert.Equal(expectedLives == 0, rt.GetGlobal<bool>("GameOver"));
        }

        rt.Frames(10);
        Assert.Empty(rt.EntitiesWith("Ship"));               // no respawn after game over
        Assert.True(rt.GetGlobal<bool>("GameOver"));
        Assert.Equal(120, rt.GetGlobal<int>("Score"));

        rt.Frame(Key.Enter);
        Assert.False(rt.GetGlobal<bool>("GameOver"));
        Assert.Equal(3, rt.GetGlobal<int>("Lives"));        // StartingLives, as in the first game
        Assert.Equal(0, rt.GetGlobal<int>("Score"));
        Assert.Equal(0, rt.GetGlobal<int>("Wave"));          // "new game": StartWave clears the field in the next frame
        rt.Frames(2);
        Assert.Equal(1, rt.GetGlobal<int>("Wave"));
        rt.TheShip();                                         // the ship is back
        Assert.Equal(4, rt.EntitiesWith("AsteroidSize").Count); // a fresh first wave (the old asteroid is gone)
        Assert.DoesNotContain(rt.EntitiesWith("AsteroidSize"), e => rt.PositionOf(e) == Demo.ShipSpawn);
    }

    [Fact]
    public void TheBlackHoleIsWiredIntoTheGraph()
    {
        var a = Demo.Analyze();
        a.AssertNoErrors();
        var g = a.Graph;
        Assert.Equal(NodeKinds.Variable, g.Node("BlackHoleMass")?.Kind);
        Assert.Equal(NodeKinds.Variable, g.Node("EventHorizon")?.Kind);
        Assert.True(g.Node("Gravity")?.PerEntity);
        Assert.Null(g.Node("BlackHolePull"));                // a helper

        // Gravity reads Position as it was at the start of the frame and adds to Velocity: no ordering against Integrate.
        Assert.True(a.HasEdge("DeltaTime", "Gravity", EdgeKinds.OnSet));
        Assert.True(a.HasEdge("Position", "Gravity", EdgeKinds.Read));
        Assert.Equal("add", Edge(a, "Gravity", "Velocity").Mark);
        Assert.True(a.HasEdge("BlackHoleMass", "Gravity", EdgeKinds.Read));
        Assert.Equal("add", Edge(a, "DrawBlackHole", "Screen").Mark);
        Assert.True(a.HasEdge("EventHorizon", "ShipCrash", EdgeKinds.Read)); // a ship falling in is a crash
        Assert.True(a.HasEdge("DeltaTime", "Swallow", EdgeKinds.OnSet));
    }

    [Fact]
    public void GravityPullsTheShipTowardTheCenter()
    {
        using var rt = Demo.Start();
        rt.Frame();
        rt.SetGlobal("BlackHoleEnabled", true);           // wave 1 has no black hole
        var ship = rt.TheShip();
        rt.Frames(60);
        var moved = rt.PositionOf(ship);
        Assert.True(moved.X < Demo.ShipSpawn.X - 3, $"the ship should drift toward the black hole, but is at {moved}");
        Assert.Equal(Demo.ShipSpawn.Y, moved.Y, 1);          // level with the hole: pulled straight sideways
        Assert.True(rt.GetComponent<Vector2>("Velocity", ship).X < 0);
    }

    [Fact]
    public void WithoutMassThereIsNoPull()
    {
        using var rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frame();
        rt.Frames(60);
        Assert.Equal(Demo.ShipSpawn, rt.PositionOf(rt.TheShip()));
    }

    [Fact]
    public void AsteroidsThatFallInVanishWithoutPointsOrPieces()
    {
        using var rt = Demo.Start();
        rt.Frame();
        rt.SetGlobal("BlackHoleEnabled", true);
        rt.ClearAsteroids();
        var doomed = rt.PlaceAsteroid(Demo.BlackHole + new Vector2(60, 60), "Large");
        rt.PlaceAsteroid(new Vector2(60, 60), "Large");      // keeps the wave going
        var frames = 0;
        while (rt.EntitiesWith("AsteroidSize").Contains(doomed) && frames++ < 120) rt.Frame();
        Assert.DoesNotContain(doomed, rt.EntitiesWith("AsteroidSize"));
        Assert.Equal(["Large"], rt.AsteroidSizes());           // no pieces
        Assert.Equal(0, rt.GetGlobal<int>("Score"));          // no points
        Assert.Equal(1, rt.GetGlobal<int>("Wave"));
    }

    [Fact]
    public void AShipThatFallsInIsLostEvenWhileInvulnerable()
    {
        using var rt = Demo.Start();
        rt.Frame();
        rt.SetGlobal("BlackHoleEnabled", true);
        var ship = rt.TheShip();
        var info = rt.GetComponent("Ship", ship)!;           // the demo's own ShipInfo record
        Assert.True((float)info.GetType().GetProperty("Invulnerable")!.GetValue(info)! > 0);
        rt.SetComponentJson("Position", ship, $$"""{"X":{{Demo.BlackHole.X + 5}},"Y":{{Demo.BlackHole.Y}}}""");
        rt.Frame();
        Assert.Equal(2, rt.GetGlobal<int>("Lives"));         // exactly one life, though it was also invulnerable
        rt.Frames(2);
        Assert.True(Vector2.Distance(Demo.ShipSpawn, rt.PositionOf(rt.TheShip())) < 1); // a fresh ship at the spawn point (already drifting)
    }

    private const string PlayScript = """
        [
          { "frame": 10, "down": ["Left"] },
          { "frame": 30, "down": ["Up"] },
          { "frame": 70, "down": [] },
          { "frame": 75, "pressed": ["Space"] },
          { "frame": 85, "pressed": ["Space"] },
          { "frame": 100, "down": ["Right", "Up"] },
          { "frame": 130, "down": [], "pressed": ["Space"] },
          { "frame": 200, "down": ["Left"], "pressed": ["Space"] },
          { "frame": 260, "down": ["Up"] },
          { "frame": 320, "down": [], "pressed": ["Space"] },
          { "frame": 400, "pressed": ["Space"] },
          { "frame": 500, "pressed": ["Enter"] }
        ]
        """;

    private static string Play(long seed, int frames = 600)
    {
        using var rt = Demo.Start(seed);
        var script = InputScript.Parse(PlayScript);
        for (var i = 0; i < frames; i++) rt.RunFrame(script.StateFor(rt.FrameCount));
        return StateJson.Dump(rt);
    }

    [Fact]
    public void SameSeedAndScriptGiveIdenticalState()
    {
        var first = Play(7);
        Assert.Equal(first, Play(7));
        Assert.NotEqual(first, Play(8));
    }
}
