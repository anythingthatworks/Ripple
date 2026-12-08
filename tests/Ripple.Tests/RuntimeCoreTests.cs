using System.Text;
using Ripple.Builtins;
using Ripple.Compiler;
using Ripple.Core;
using Ripple.Runtime;

namespace Ripple.Tests;

/// <summary>M2: instants, definitions, happenings, settling, conflicts, Next, coming into existence (REACTIONS_SPEC 3–6).</summary>
public class RuntimeCoreTests
{
    [Fact]
    public void ADefinitionIsSettledButAReactionReadingItSeesTheStart()
    {
        using RippleRuntime rt = Run.Start("int Lives = 3;", "bool GameOver => Lives <= 0;", "bool SeenByRead = false;", "bool SeenByTrigger = false;",
            "void On(bool KeyK) { if (KeyK) Lives = 0; }",
            "void On(Written<float> DeltaTime) { SeenByRead = GameOver; }",
            "void On(bool GameOver) { SeenByTrigger = GameOver; }");
        rt.Frames(2);
        Assert.False(rt.GetGlobal<bool>("GameOver"));
        rt.Frame(Key.K);
        Assert.True(rt.GetGlobal<bool>("GameOver"));          // settled in the same instant
        Assert.True(rt.GetGlobal<bool>("SeenByTrigger"));     // the reaction on it ran in that instant
        Assert.False(rt.GetGlobal<bool>("SeenByRead"));       // a read sees the start of the instant
        rt.Frame();
        Assert.True(rt.GetGlobal<bool>("SeenByRead"));
    }

    [Fact]
    public void AReactionTriggeredByADefinitionRunsInTheSameInstant()
    {
        using RippleRuntime rt = Run.Start("int Score = 0;", "bool Winning => Score >= 100;", "long WonAt = -1;",
            "void On(bool KeySpace) { if (KeySpace) Score += 100; }",
            "void On(bool Winning) { if (Winning) WonAt = FrameCount; }");
        rt.Frames(2);
        long frame = rt.Frame(Key.Space).Frame;
        Assert.Equal(frame, rt.GetGlobal<long>("WonAt"));
    }

    [Fact]
    public void DefinitionsChainAndTriggersOnlyFireOnARealChange()
    {
        using RippleRuntime rt = Run.Start("int A = 1;", "int Double => A * 2;", "bool Big => Double > 10;", "int BigChanges = 0;",
            "void On(Written<float> DeltaTime) { A = A + 1; }",
            "void On(Changed<bool> Big) { BigChanges += 1; }");
        rt.Frames(8);
        Assert.Equal(9, rt.GetGlobal<int>("A"));
        Assert.Equal(18, rt.GetGlobal<int>("Double"));
        Assert.True(rt.GetGlobal<bool>("Big"));
        Assert.Equal(2, rt.GetGlobal<int>("BigChanges")); // coming into existence, then false → true
    }

    [Fact]
    public void PerEntityDefinitionsFollowTheirComponentsAndCanBeIterated()
    {
        using RippleRuntime rt = Run.Start("Component<Vector2> Velocity;", "float Speed(in Vector2 Velocity) => Velocity.Length();", "float Total = 0;",
            "void On(Written<bool> Started) { for (int i = 1; i <= 2; i++) { Entity e = Spawn(); Velocity[e] = new Vector2(3 * i, 4 * i); } }",
            "void On(Written<float> DeltaTime, ref Vector2 Velocity) { Velocity *= 2; }",
            "void On(Written<long> FrameCount) { float t = 0f; foreach ((Entity e, float s) in Speed) t += s; Total = t; }");
        rt.Frame();                                  // spawned: Speed applies from the end of the instant
        List<Entity> ids = rt.EntitiesWith("Speed").ToList();
        Assert.Equal([5f, 10f], ids.Select(e => rt.GetComponent<float>("Speed", e)));
        rt.Frame();                                  // Velocity doubles; Speed follows in the same instant
        Assert.Equal([10f, 20f], ids.Select(e => rt.GetComponent<float>("Speed", e)));
        Assert.Equal(15f, rt.GetGlobal<float>("Total")); // a reaction reads the start of the instant
    }

    [Fact]
    public void AdditiveDefinitionsSumTheirPartsInKeyOrder()
    {
        using RippleRuntime rt = Run.Start("Component<Vector2> Spot;", "Component<bool> Big;",
            "void On(Written<bool> Started) { Entity a = Spawn(); Spot[a] = Vector2.One; Entity b = Spawn(); Spot[b] = Vector2.Zero; Big[b] = true; }",
            "DrawList Screen => Text(\"title\", 0, 0, 10, Color.White);",
            "DrawList Screen(in Vector2 Spot) => Circle(Spot, 1, Color.Red);",
            "DrawList Screen(in Vector2 Spot, in bool Big) => Circle(Spot, 9, Color.Blue);");
        rt.Frames(2);
        DrawList screen = rt.Screen.Value;
        Assert.Equal(4, screen.Count);
        Assert.IsType<TextCommand>(screen[0]);                        // the part with no entity set first
        Assert.Equal(9, ((CircleCommand)screen[1]).Radius);           // "Big Spot" before "Spot"
        Assert.Equal(1, ((CircleCommand)screen[2]).Radius);           // then each entity, by id
        Assert.Equal(new System.Numerics.Vector2(1, 1), ((CircleCommand)screen[2]).Center);
    }

    [Fact]
    public void TwoAddsFromDifferentKeysMakeTwoWritesAndOneChange()
    {
        using RippleRuntime rt = Run.Start("int Score = 0;", "int SetRuns = 0;", "int ChangeRuns = 0;", "int Old = -1;", "int New = -1;",
            "void On(bool KeySpace) { if (KeySpace) Score += 100; }",
            "void On(Written<bool> KeySpace) { if (KeySpace.Value && !KeySpace.Old) Score += 100; }",
            "void On(Written<int> Score) { SetRuns += 1; }",
            "void On(Changed<int> Score) { ChangeRuns += 1; Old = Score.Old; New = Score.New; }");
        rt.Frames(2);
        Assert.Equal(1, rt.GetGlobal<int>("SetRuns"));    // the initializer's write
        Assert.Equal(1, rt.GetGlobal<int>("ChangeRuns"));

        FrameReport report = rt.Frame(Key.Space);
        Assert.Equal(200, rt.GetGlobal<int>("Score"));
        Assert.Equal(3, rt.GetGlobal<int>("SetRuns"));
        Assert.Equal(2, rt.GetGlobal<int>("ChangeRuns"));
        Assert.Equal((0, 200), (rt.GetGlobal<int>("Old"), rt.GetGlobal<int>("New")));
        List<Happening> writes = report.Trace!.Happenings.Where(h => h.Variable == "Score").ToList();
        Assert.Equal(2, writes.Count);
        Assert.All(writes, h => { Assert.Equal(0, h.Old); Assert.Equal(100, h.New); });
    }

    [Fact]
    public void WritingTheSameValueFiresOnWrittenButNotOnChange()
    {
        using RippleRuntime rt = Run.Start("int X = 5;", "int SetRuns = 0;", "int ChangeRuns = 0;",
            "void On(Written<float> DeltaTime) { X = 5; }",
            "void On(Written<int> X) { SetRuns += 1; }",
            "void On(int X) { ChangeRuns += 1; }");
        rt.Frames(6);
        Assert.Equal(7, rt.GetGlobal<int>("SetRuns"));    // the initializer's write, then one per instant
        Assert.Equal(1, rt.GetGlobal<int>("ChangeRuns")); // coming into existence only
    }

    [Fact]
    public void ANextLinkDeliversExactlyOneInstantLater()
    {
        using RippleRuntime rt = Run.Start("int Kicks = 0;", "long SeenAt = -1;",
            "void On(bool KeySpace) { if (KeySpace) Kicks += 1; }",
            "void On(Next<int> Kicks) { SeenAt = FrameCount; }");
        rt.Frames(3);
        Assert.Equal(1L, rt.GetGlobal<long>("SeenAt"));   // the first instant's change arrives in the second
        long kicked = rt.Frame(Key.Space).Frame;
        Assert.Equal(1L, rt.GetGlobal<long>("SeenAt"));
        rt.Frame();
        Assert.Equal(kicked + 1, rt.GetGlobal<long>("SeenAt"));
    }

    [Fact]
    public void ASelfTogglingNextLoopAlternatesEveryFrame()
    {
        using RippleRuntime rt = Run.Start("bool Blink = false;", "void On(Next<bool> Blink) { this.Blink = !Blink.Value; }");
        List<bool> seen = new List<bool>();
        for (int i = 0; i < 6; i++) { rt.Frame(); seen.Add(rt.GetGlobal<bool>("Blink")); }
        Assert.Equal([false, true, false, true, false, true], seen);
    }

    [Fact]
    public void ResultsDoNotDependOnTheTiebreak()
    {
        ProgramSource source = ProgramSource.FromDirectory(Demo.Directory);
        InputScript script = InputScript.Parse("""
            [{"frame": 3, "pressed": ["Space"]}, {"frame": 10, "down": ["Left", "Up"]}, {"frame": 60, "down": ["Right"]},
             {"frame": 90, "down": []}, {"frame": 95, "pressed": ["Space"]}, {"frame": 120, "pressed": ["Space"]}]
            """);
        string RunWith(bool reverse)
        {
            CompiledProgram compiled = Ripple.Compiler.ProgramCompiler.Compile(source).Program!;
            using RippleRuntime rt = new RippleRuntime(compiled, new RuntimeOptions { ReverseTiebreak = reverse, ThrowOnListenerError = true });
            for (int f = 0; f < 400; f++) rt.RunFrame(script.StateFor(f));
            return CanonicalState(rt);
        }
        Assert.Equal(RunWith(false), RunWith(true));
    }

    /// <summary>
    /// The state without entity ids: every global, and each component's values sorted. Spawn hands out ids in call order,
    /// which follows the schedule, so the tiebreak may change which id an entity gets but nothing else (see DECISIONS.md).
    /// </summary>
    private static string CanonicalState(RippleRuntime rt)
    {
        StringBuilder sb = new System.Text.StringBuilder();
        foreach ((string? name, StateStore.GlobalSlot? slot) in rt.State.Globals.OrderBy(g => g.Key, StringComparer.Ordinal))
            sb.Append(name).Append('=').Append(StateJson.Serialize(slot.Cell.Committed)).AppendLine();
        foreach ((string? name, StateStore.TableSlot? slot) in rt.State.Tables.OrderBy(t => t.Key, StringComparer.Ordinal))
            sb.Append(name).Append(':').AppendJoin(',', slot.Table.Live.Values.Select(StateJson.Serialize).Order(StringComparer.Ordinal)).AppendLine();
        return sb.Append(rt.Entities.Live.Count).ToString();
    }

    [Fact]
    public void SpawnedComponentsAndDefinitionsFireInTheNextInstantExactlyOnce()
    {
        using RippleRuntime rt = Run.Start("Component<int> Hp;", "bool Healthy(in int Hp) => Hp > 0;", "int HpRuns = 0;", "int HealthyRuns = 0;", "long HpFrame = -1;",
            "void On(bool KeySpace) { if (!KeySpace) return; Entity e = Spawn(); Hp[e] = 5; }",
            "void On(Entity e, Written<int> Hp) { HpRuns += 1; HpFrame = FrameCount; }",
            "void On(Entity e, bool Healthy) { HealthyRuns += 1; }");
        rt.Frame();
        long spawned = rt.Frame(Key.Space).Frame;
        Assert.Equal(0, rt.GetGlobal<int>("HpRuns"));
        rt.Frames(4);
        Assert.Equal(1, rt.GetGlobal<int>("HpRuns"));
        Assert.Equal(1, rt.GetGlobal<int>("HealthyRuns"));
        Assert.Equal(spawned + 1, rt.GetGlobal<long>("HpFrame"));
    }

    [Fact]
    public void FirstInstantFiresInitializersAndDefinitionsOnceAndReloadDoesNotRefire()
    {
        using RippleRuntime rt = Run.Start("int Score = 0;", "bool Zero => Score == 0;", "int Runs = 0;", "int ZeroRuns = 0;",
            "void On(int Score) { Runs += 1; }", "void On(bool Zero) { ZeroRuns += 1; }");
        rt.Frames(3);
        Assert.Equal((1, 1), (rt.GetGlobal<int>("Runs"), rt.GetGlobal<int>("ZeroRuns")));

        rt.RequestSwap(Run.Compile("int Score = 0;", "bool Zero => Score == 0;", "int Runs = 0;", "int ZeroRuns = 0;", "int Extra = 7;", "int ExtraRuns = 0;",
            "void On(int Score) { Runs += 1; }", "void On(bool Zero) { ZeroRuns += 1; }", "void On(int Extra) { ExtraRuns += 1; }"));
        rt.Frames(3);
        Assert.Equal((1, 1), (rt.GetGlobal<int>("Runs"), rt.GetGlobal<int>("ZeroRuns")));
        Assert.Equal(1, rt.GetGlobal<int>("ExtraRuns"));
    }

    [Fact]
    public void SameSeedAndInputGiveIdenticalState()
    {
        ProgramSource source = ProgramSource.FromDirectory(Demo.Directory);
        InputScript script = InputScript.Parse("""[{"frame": 5, "pressed": ["Space"]}, {"frame": 20, "down": ["Up"]}, {"frame": 50, "down": []}]""");
        string RunWith(long seed)
        {
            CompiledProgram compiled = Ripple.Compiler.ProgramCompiler.Compile(source).Program!;
            using RippleRuntime rt = new RippleRuntime(compiled, new RuntimeOptions { RunSeed = seed, ThrowOnListenerError = true });
            for (int f = 0; f < 300; f++) rt.RunFrame(script.StateFor(f));
            return StateJson.Dump(rt);
        }
        Assert.Equal(RunWith(42), RunWith(42));
        Assert.NotEqual(RunWith(42), RunWith(43));
    }

    [Fact]
    public void SetConflictsAreRecordedAndTheLastSetterWins()
    {
        using RippleRuntime rt = Run.Start(new RuntimeOptions(), "int Target = 0;", "int Seen = 0;",
            "void On(Written<float> DeltaTime) { Target = 1; }",
            "void On(Written<long> FrameCount) { Target = 2; }",
            "void On(int Target) { Seen = Target; }");
        FrameReport report = rt.Frame();
        Assert.Contains("Target", report.Trace!.Conflicts);
        Assert.Single(rt.RuntimeDiagnostics, d => d.Code == Codes.SetConflictAtRuntime);
    }

    [Fact]
    public void ReadsSeeTheStartAndAReactionSeesItsOwnWrites()
    {
        using RippleRuntime rt = Run.Start("int X = 1;", "int Y = 0;", "int Z = 0;",
            "void On(Written<float> DeltaTime) { X = X * 2; Y = X; }",
            "void On(Written<long> FrameCount) { Z = X; }");
        rt.Frames(3);
        Assert.Equal(8, rt.GetGlobal<int>("X"));
        Assert.Equal(8, rt.GetGlobal<int>("Y"));
        Assert.Equal(4, rt.GetGlobal<int>("Z"));
    }

    [Fact]
    public void ScreenIsTheSumOfItsPartsAndDefinitionsSeeThisInstant()
    {
        using RippleRuntime rt = Run.Start("int N = 0;", "void On(Written<float> DeltaTime) { N += 1; }",
            "DrawList Screen => Text(N.ToString(), 0, 0, 10, Color.White) + Line(Vector2.Zero, Vector2.One, Color.Blue);");
        rt.Frames(3);
        Assert.Equal(2, rt.Screen.Value.Count);
        Assert.Equal("3", ((TextCommand)rt.Screen.Value[0]).Text); // the settled N
    }

    [Fact]
    public void ReactionErrorsAreReportedAndDoNotStopTheInstant()
    {
        using RippleRuntime rt = Run.Start(new RuntimeOptions(), "int Divisor = 0;", "int Result = 0;", "int Other = 0;",
            "void On(Written<float> DeltaTime) { Result = 10 / Divisor; }",
            "void On(Written<long> FrameCount) { Other = (int)FrameCount.Value + 1; }");
        rt.Frames(2);
        Assert.Equal(2, rt.GetGlobal<int>("Other"));
        RippleDiagnostic d = Assert.Single(rt.RuntimeDiagnostics);
        Assert.Equal(Codes.RuntimeError, d.Code);
        Assert.Contains("DivideByZeroException", d.Message);
    }

    [Fact]
    public void HostEditsCountAsWrittenAndChangedInTheNextInstant()
    {
        using RippleRuntime rt = Run.Start("int Input = 1;", "int Double => Input * 2;", "int Seen = 0;", "void On(int Double) { Seen = Double; }");
        rt.Frames(3);
        Assert.Equal(2, rt.GetGlobal<int>("Seen"));
        rt.SetGlobal("Input", 5);
        rt.Frame();
        Assert.Equal(10, rt.GetGlobal<int>("Seen"));
    }
}
