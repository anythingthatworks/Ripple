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

    /// <summary>The ship control reaction (it holds the Thrust and Drag constants).</summary>
    public const string ShipControl = "ShipControl";

    private static string FindDemo([System.Runtime.CompilerServices.CallerFilePath] string sourceFile = "")
    {
        // Look above the test binaries first, then above this source file (for builds with a custom OutDir).
        foreach (string? start in new[] { AppContext.BaseDirectory, Path.GetDirectoryName(sourceFile) ?? "" })
        {
            for (DirectoryInfo? dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
            {
                string candidate = Path.Combine(dir.FullName, "demo", "asteroids");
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
        CompileResult result = ProgramCompiler.Compile(ProgramSource.FromDirectory(Directory));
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

    /// <summary>Puts a black hole in the middle, as from wave 2 on.</summary>
    public static Entity AddBlackHole(this RippleRuntime rt) =>
        rt.SpawnNow(new Dictionary<string, string>
        {
            ["Position"] = $$"""{"X":{{BlackHole.X}},"Y":{{BlackHole.Y}}}""",
            ["BlackHole"] = "true",
        });

    public static Vector2 PositionOf(this RippleRuntime rt, Entity e) => rt.GetComponent<Vector2>("Position", e);

    public static void ClearAsteroids(this RippleRuntime rt)
    {
        foreach (Entity e in rt.EntitiesWith("AsteroidSize")) rt.DestroyNow(e);
    }

    public static Entity PlaceAsteroid(this RippleRuntime rt, Vector2 position, string size = "Large") =>
        rt.SpawnNow(new Dictionary<string, string>
        {
            ["Position"] = $$"""{"X":{{position.X}},"Y":{{position.Y}}}""",
            ["Velocity"] = """{"X":0,"Y":0}""",
            ["Rotation"] = "0",
            ["AsteroidSize"] = $"\"{size}\"",
        });

    public static List<string> AsteroidSizes(this RippleRuntime rt) =>
        rt.EntitiesWith("AsteroidSize").Select(e => rt.GetComponent("AsteroidSize", e)!.ToString()!).ToList();
}

/// <summary>M3: the Asteroids demo on definitions and reactions, verified headlessly with scripted input.</summary>
public class DemoTests
{
    private const string EachFrame = "Collisions";
    private const string Move = "Move";
    private const string Control = "ShipControl";

    [Fact]
    public void GraphShowsTriggersDefinitionsWritesAndTheWorld()
    {
        ProgramAnalysis a = Demo.Analyze();
        a.AssertClean();
        ProgramGraph g = a.Graph;
        GraphNode Node(string id) => g.Node(id) ?? throw new Xunit.Sdk.XunitException($"no node {id}");

        // Two node kinds; components, definitions and the world are badges.
        foreach (string? v in new[] { "Score", "Lives", "Wave", "GameOver", "CanFire", "FieldClear", "ShipMissing", "Screen" })
            Assert.Equal(NodeKinds.Variable, Node(v).Kind);
        foreach (string? d in new[] { "GameOver", "CanFire", "FieldClear", "ShipMissing", "ScoreText", "WaveText", "BlackHoles", "Radius", "Invulnerable", "Screen" })
            Assert.True(Node(d).Defined, d);
        foreach (string? c in new[] { "Position", "Velocity", "Rotation", "Lifetime", "AsteroidSize", "Ship", "Bullet", "Hit", "Crash", "ShieldUntil", "BlackHole", "Radius", "Invulnerable" })
            Assert.True(Node(c).PerEntity, c);
        foreach (string? i in new[] { "DeltaTime", "Time", "KeySpace", "KeyEnter", "ScreenWidth" }) Assert.Equal("input", Node(i).World);
        Assert.Equal("output", Node("Screen").World);
        Assert.Equal(NodeKinds.Reaction, Node(Move).Kind);
        Assert.True(Node(Move).PerEntity);
        Assert.Equal("each frame, per Position, Velocity", Node(Move).Label);

        // Per-frame logic triggers on every write of DeltaTime; moving and wrapping are one reaction.
        Assert.True(a.HasEdge("DeltaTime", Move, EdgeKinds.Trigger));
        Assert.Equal("write", g.Edges.Single(e => e.From == "DeltaTime" && e.To == Move).Mark);
        Assert.Equal("set", Edge(a, Move, "Position").Mark);

        // Firing reacts to a definition that combines the key with the game state.
        Assert.True(a.HasEdge("KeySpace", "CanFire", EdgeKinds.Defines));
        Assert.True(a.HasEdge("GameOver", "CanFire", EdgeKinds.Defines));
        Assert.True(a.HasEdge("CanFire", "FireBullets", EdgeKinds.Trigger));
        Assert.True(a.HasEdge("KeyEnter", "Restart", EdgeKinds.Trigger));

        // Hits are a component written by the collision and reacted to on every write.
        Assert.Equal("set", Edge(a, EachFrame, "Hit").Mark);
        Assert.True(a.HasEdge("Hit", "ScoreAndSplit", EdgeKinds.Trigger));
        Assert.Equal("add", Edge(a, "ScoreAndSplit", "Score").Mark);
        Assert.Equal("set", Edge(a, "Restart", "Score").Mark);
        Assert.True(a.HasEdge("Lives", "GameOver", EdgeKinds.Defines));
        Assert.True(a.HasEdge("Crash", "LoseLife", EdgeKinds.Trigger));
        Assert.Equal("add", Edge(a, "LoseLife", "Lives").Mark);

        // The wave restarts one frame after the field clears: the only Next in the demo, and no loop.
        Assert.True(a.HasEdge("FieldClear", "StartWave", EdgeKinds.Next));
        Assert.Empty(g.Loops);
        Assert.DoesNotContain(g.Nodes, n => n.Conflict == true);

        // Recoil adds to the ship's velocity; bullets are only initialized.
        Assert.Equal("add", Edge(a, "FireBullets", "Velocity").Mark);
        Assert.True(a.HasEdge("FireBullets", "Bullet", EdgeKinds.SpawnInit));

        // Reads never order anything.
        Assert.True(a.HasEdge("Position", EachFrame, EdgeKinds.Read));
        Assert.True(a.HasEdge(EachFrame, "Velocity", EdgeKinds.Write));

        // The screen is defined in parts, one per kind of thing drawn.
        Assert.Equal(["", "AsteroidSize Position Radius Rotation", "BlackHole Position", "Bullet Position", "Invulnerable Position Rotation Ship"],
            a.Definitions["Screen"].Parts.Select(p => p.Key));
        Assert.True(a.HasEdge("Position", "Screen", EdgeKinds.Defines));

        // Pure helpers are not in the graph.
        foreach (string? h in new[] { "Wrap", "CirclesOverlap", "ShipVertices" })
        {
            Assert.Null(g.Node(h));
            Assert.True(a.Helpers.ContainsKey(h));
        }
    }

    private static GraphEdge Edge(ProgramAnalysis a, string from, string to) =>
        a.Graph.Edges.Single(e => e.From == from && e.To == to && e.Kind == EdgeKinds.Write);

    [Fact]
    public void TheDemoHasNoPreviousNamedFunctionsOrOrderingComments()
    {
        ProgramAnalysis a = Demo.Analyze();
        foreach ((string? name, string? text) in Demo.Fragments())
        {
            Assert.DoesNotContain("Previous", text);
            Assert.DoesNotContain("cycle", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("Keys.", text);
            Assert.DoesNotContain("Event<", text);
            Assert.DoesNotContain("Screen +=", text);
        }
        Assert.All(a.Listeners.Keys, id => Assert.DoesNotContain(" ", id)); // every reaction is named by what it does (D101)
    }

    [Fact]
    public void ScriptedPlayHasNoSetConflicts()
    {
        using RippleRuntime rt = Demo.Start(7);
        InputScript script = InputScript.Parse(PlayScript);
        for (int i = 0; i < 600; i++)
        {
            FrameReport report = rt.RunFrame(script.StateFor(rt.FrameCount));
            Assert.Empty(report.Trace!.Conflicts);
        }
        Assert.DoesNotContain(rt.RuntimeDiagnostics, d => d.Code == Codes.SetConflictAtRuntime);
    }

    [Fact]
    public void TheScreenIsDefinedFromTheHudAndEveryEntity()
    {
        using RippleRuntime rt = Demo.Start();
        rt.Frames(2);                                        // the first wave starts in the second frame
        rt.Frames(2);
        Assert.Contains(rt.Screen.Value, c => c is TextCommand { Text: "0" });       // the score
        Assert.Contains(rt.Screen.Value, c => c is TextCommand { Text: "WAVE 1" });
        Assert.Contains(rt.Screen.Value, c => c is TriangleLinesCommand);           // the ship and the lives
        Assert.Equal("WAVE 1", rt.GetGlobal<string>("WaveText"));

        rt.SetGlobal("Score", 120);
        rt.Frame();
        Assert.Contains(rt.Screen.Value, c => c is TextCommand { Text: "120" });
    }

    [Fact]
    public void HoldingUpMovesTheShipAndItWrapsAtTheEdge()
    {
        using RippleRuntime rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frames(2);                                        // the first wave starts in the second frame
        Entity ship = rt.TheShip();
        Vector2 start = rt.PositionOf(ship);
        Assert.Equal(Demo.ShipSpawn, start);

        for (int i = 0; i < 60; i++) rt.Frame(Key.Up);
        Vector2 moved = rt.PositionOf(ship);
        Assert.True(start.Y - moved.Y > 50, $"ship should have moved up, but went from {start} to {moved}");
        Assert.Equal(start.X, moved.X, 1);                  // facing straight up
        Assert.True(rt.GetComponent<Vector2>("Velocity", ship).Y < -100);

        // Keep thrusting until the ship crosses the top edge and reappears at the bottom.
        bool wrapped = false;
        float previousY = moved.Y;
        for (int i = 0; i < 120 && !wrapped; i++)
        {
            rt.Frame(Key.Up);
            float y = rt.PositionOf(ship).Y;
            wrapped = y > previousY + 300;
            previousY = y;
        }
        Assert.True(wrapped, "ship should wrap from the top edge to the bottom");
        Assert.True(previousY > 500);
        Assert.Equal(3, rt.GetGlobal<int>("Lives")); // no crash on the way
    }

    [Fact]
    public void ShipWrapsHorizontally()
    {
        using RippleRuntime rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frames(2);                                        // the first wave starts in the second frame
        Entity ship = rt.TheShip();
        rt.SetComponentJson("Position", ship, """{"X":798,"Y":300}""");
        rt.SetComponentJson("Velocity", ship, """{"X":300,"Y":0}""");
        rt.Frames(3);
        Assert.InRange(rt.PositionOf(ship).X, 0, 20);
    }

    [Fact]
    public void FiringAtAPlacedAsteroidScoresAndSplitsIt()
    {
        using RippleRuntime rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frames(2);                                        // the first wave starts in the second frame
        rt.ClearAsteroids();
        rt.PlaceAsteroid(Demo.AheadOfShip);
        rt.Frame();
        Assert.Equal(["Large"], rt.AsteroidSizes());

        rt.Frame(Key.Space);
        int frames = 0;
        while (rt.GetGlobal<int>("Score") == 0 && frames++ < 60) rt.Frame();
        Assert.Equal(20, rt.GetGlobal<int>("Score"));
        Assert.Empty(rt.EntitiesWith("Bullet"));             // the bullet was used up

        // The pieces are spawned in the hit frame and are already live afterwards.
        Assert.Equal(["Medium", "Medium"], rt.AsteroidSizes());
        rt.Frames(2);
        Assert.Equal(1, rt.GetGlobal<int>("Wave"));          // splitting did not count as clearing the wave
    }

    [Fact]
    public void SmallAsteroidsAreDestroyedWithoutSplitting()
    {
        using RippleRuntime rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frames(2);                                        // the first wave starts in the second frame
        rt.ClearAsteroids();
        rt.PlaceAsteroid(Demo.AheadOfShip, "Small");
        rt.PlaceAsteroid(new Vector2(100, 100), "Large");    // keeps the wave going
        rt.Frame(Key.Space);
        rt.Frames(40);
        Assert.Equal(100, rt.GetGlobal<int>("Score"));
        Assert.Equal(["Large"], rt.AsteroidSizes());
    }

    [Fact]
    public void HoldingSpaceFiresOnce()
    {
        using RippleRuntime rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frames(2);                                        // the first wave starts in the second frame
        rt.ClearAsteroids();
        rt.PlaceAsteroid(new Vector2(60, 560));              // out of the line of fire
        for (int i = 0; i < 10; i++) rt.Frame(Key.Space);
        Assert.Single(rt.EntitiesWith("Bullet"));            // CanFire turned true once
    }

    [Fact]
    public void BulletsExpire()
    {
        using RippleRuntime rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frames(2);                                        // the first wave starts in the second frame
        rt.ClearAsteroids();
        rt.PlaceAsteroid(new Vector2(60, 560));              // out of the line of fire
        rt.Frame(Key.Space);
        rt.Frame();
        Assert.Single(rt.EntitiesWith("Bullet"));
        rt.Frames(70);                                       // lifetime is 1.1 s
        Assert.Empty(rt.EntitiesWith("Bullet"));
    }

    [Fact]
    public void ClearingTheWaveStartsALargerOneAFrameLater()
    {
        using RippleRuntime rt = Demo.Start();
        rt.Frames(2);
        Assert.Equal(1, rt.GetGlobal<int>("Wave"));
        Assert.Equal(4, rt.EntitiesWith("AsteroidSize").Count);
        rt.ClearAsteroids();
        rt.Frame();
        Assert.True(rt.GetGlobal<bool>("FieldClear"));
        Assert.Equal(1, rt.GetGlobal<int>("Wave"));          // Next: the wave starts in the following frame
        rt.Frames(2);
        Assert.Equal(2, rt.GetGlobal<int>("Wave"));
        Assert.Equal(5, rt.EntitiesWith("AsteroidSize").Count);
        Assert.Single(rt.EntitiesWith("BlackHole"));         // wave 2 brings the black hole
    }

    [Fact]
    public void CrashingCostsLivesUntilGameOverAndEnterRestarts()
    {
        using RippleRuntime rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frames(2);                                        // the first wave starts in the second frame
        rt.SetGlobal("Score", 120);
        rt.ClearAsteroids();
        rt.PlaceAsteroid(Demo.ShipSpawn);                    // right on top of the ship's spawn point

        for (int expectedLives = 2; expectedLives >= 0; expectedLives--)
        {
            // Wait for a ship, end its shield, and let it hit the asteroid.
            int waited = 0;
            while (rt.EntitiesWith("Ship").Count == 0 && waited++ < 10) rt.Frame();
            Entity ship = rt.TheShip();
            rt.SetComponentJson("ShieldUntil", ship, "0");
            rt.Frames(2);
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
        Assert.Equal(0, rt.GetGlobal<int>("Wave"));          // "new game": the field is cleared in the next frame
        rt.Frames(3);
        Assert.Equal(1, rt.GetGlobal<int>("Wave"));
        rt.TheShip();                                         // the ship is back
        Assert.Equal(4, rt.EntitiesWith("AsteroidSize").Count); // a fresh first wave (the old asteroid is gone)
        Assert.DoesNotContain(rt.EntitiesWith("AsteroidSize"), e => rt.PositionOf(e) == Demo.ShipSpawn);
    }

    [Fact]
    public void TheBlackHoleIsWiredIntoTheGraph()
    {
        ProgramAnalysis a = Demo.Analyze();
        a.AssertNoErrors();
        ProgramGraph g = a.Graph;
        Assert.Equal(NodeKinds.Variable, g.Node("BlackHoleMass")?.Kind);
        Assert.Equal(NodeKinds.Variable, g.Node("EventHorizon")?.Kind);
        Assert.Null(g.Node("BlackHolePull"));                // a helper

        // Gravity reads where the black holes are and adds to Velocity in the move reaction.
        Assert.True(a.HasEdge("BlackHoles", Move, EdgeKinds.Read));
        Assert.True(a.HasEdge("BlackHoleMass", Move, EdgeKinds.Read));
        Assert.True(a.HasEdge("BlackHole", "BlackHoles", EdgeKinds.Defines));
        Assert.True(a.HasEdge("EventHorizon", "ShipCrash", EdgeKinds.Read)); // a ship falling in is a crash
        Assert.True(a.HasEdge("DeltaTime", "Swallow", EdgeKinds.Trigger));
        Assert.True(a.HasEdge("PlaceBlackHole", "BlackHole", EdgeKinds.SpawnInit));

        // Everything about black holes is one group.
        GraphGroup group = Assert.Single(g.Groups, gr => gr.Component == "BlackHole");
        Assert.Contains("BlackHoles", group.Members);
        Assert.Contains("PlaceBlackHole", group.Members);
        Assert.Contains("Swallow", group.Members);
    }

    [Fact]
    public void GravityPullsTheShipTowardTheCenter()
    {
        using RippleRuntime rt = Demo.Start();
        rt.Frames(2);                                        // the first wave starts in the second frame
        rt.AddBlackHole();                                    // wave 1 has no black hole
        Entity ship = rt.TheShip();
        rt.Frames(60);
        Vector2 moved = rt.PositionOf(ship);
        Assert.True(moved.X < Demo.ShipSpawn.X - 3, $"the ship should drift toward the black hole, but is at {moved}");
        Assert.Equal(Demo.ShipSpawn.Y, moved.Y, 1);          // level with the hole: pulled straight sideways
        Assert.True(rt.GetComponent<Vector2>("Velocity", ship).X < 0);
    }

    [Fact]
    public void WithoutMassThereIsNoPull()
    {
        using RippleRuntime rt = Demo.Start();
        rt.WithoutGravity();
        rt.Frames(2);                                        // the first wave starts in the second frame
        rt.AddBlackHole();
        rt.Frames(60);
        Assert.Equal(Demo.ShipSpawn, rt.PositionOf(rt.TheShip()));
    }

    [Fact]
    public void AsteroidsThatFallInVanishWithoutPointsOrPieces()
    {
        using RippleRuntime rt = Demo.Start();
        rt.Frames(2);                                        // the first wave starts in the second frame
        rt.AddBlackHole();
        rt.ClearAsteroids();
        Entity doomed = rt.PlaceAsteroid(Demo.BlackHole + new Vector2(60, 60), "Large");
        rt.PlaceAsteroid(new Vector2(60, 60), "Large");      // keeps the wave going
        int frames = 0;
        while (rt.EntitiesWith("AsteroidSize").Contains(doomed) && frames++ < 120) rt.Frame();
        Assert.DoesNotContain(doomed, rt.EntitiesWith("AsteroidSize"));
        Assert.Equal(["Large"], rt.AsteroidSizes());           // no pieces
        Assert.Equal(0, rt.GetGlobal<int>("Score"));          // no points
        Assert.Equal(1, rt.GetGlobal<int>("Wave"));
    }

    [Fact]
    public void AShipThatFallsInIsLostEvenWhileInvulnerable()
    {
        using RippleRuntime rt = Demo.Start();
        rt.Frames(2);                                        // the first wave starts in the second frame
        rt.AddBlackHole();
        Entity ship = rt.TheShip();
        Assert.True(rt.GetComponent<float>("ShieldUntil", ship) > rt.Time);
        rt.SetComponentJson("Position", ship, $$"""{"X":{{Demo.BlackHole.X + 5}},"Y":{{Demo.BlackHole.Y}}}""");
        rt.Frames(2);
        Assert.Equal(2, rt.GetGlobal<int>("Lives"));         // exactly one life, though it was also invulnerable
        rt.Frames(2);
        Assert.True(Vector2.Distance(Demo.ShipSpawn, rt.PositionOf(rt.TheShip())) < 3); // a fresh ship at the spawn point (already drifting)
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
        using RippleRuntime rt = Demo.Start(seed);
        InputScript script = InputScript.Parse(PlayScript);
        for (int i = 0; i < frames; i++) rt.RunFrame(script.StateFor(rt.FrameCount));
        return StateJson.Dump(rt);
    }

    [Fact]
    public void SameSeedAndScriptGiveIdenticalState()
    {
        string first = Play(7);
        Assert.Equal(first, Play(7));
        Assert.NotEqual(first, Play(8));
    }
}
