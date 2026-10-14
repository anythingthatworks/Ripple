using Ripple.Builtins;
using Ripple.Core;
using Ripple.Runtime;

namespace Ripple.Tests;

/// <summary>F2: instants, the start snapshot, happenings, settling, conflicts, deferred delivery, coming into existence.</summary>
public class RuntimeCoreTests
{
    [Fact]
    public void TriggersRunInTopologicalOrderWithinOneInstant()
    {
        using var rt = Run.Start(
            "int A = 0;", "int B = 0;", "int C = 0;",
            "void Zeta(Written<float> DeltaTime) { A = (int)FrameCount + 1; }",
            "void Alpha(int A) { B = A * 10; }",
            "void Mid(int A, int B) { C = B + A; }");
        var report = rt.Frame();
        Assert.Equal(["Zeta", "Alpha", "Mid"], report.Ran);
        // Values flow through the chain within a single instant, carried by trigger parameters.
        Assert.Equal(1, rt.GetGlobal<int>("A"));
        Assert.Equal(10, rt.GetGlobal<int>("B"));
        Assert.Equal(11, rt.GetGlobal<int>("C"));
        rt.Frame();
        Assert.Equal(22, rt.GetGlobal<int>("C"));
    }

    [Fact]
    public void TwoAddsMakeTwoHappeningsAndOneChange()
    {
        using var rt = Run.Start("int Score = 0;", "int SetRuns = 0;", "int ChangeRuns = 0;", "int Old = -1;", "int New = -1;",
            "void HitA(bool KeySpace) { if (KeySpace) Score += 100; }",
            "void HitB(bool KeySpace) { if (KeySpace) Score += 100; }",
            "void OnScoreSet(Written<int> Score) { SetRuns += 1; }",
            "void OnScoreChange(Changed<int> Score) { ChangeRuns += 1; Old = Score.Old; New = Score.New; }");
        rt.Frames(2); // the first instant: Score.s initializer is a write and a change
        Assert.Equal(1, rt.GetGlobal<int>("SetRuns"));
        Assert.Equal(1, rt.GetGlobal<int>("ChangeRuns"));

        var report = rt.Frame(Key.Space);
        Assert.Equal(200, rt.GetGlobal<int>("Score"));
        Assert.Equal(3, rt.GetGlobal<int>("SetRuns"));
        Assert.Equal(2, rt.GetGlobal<int>("ChangeRuns"));
        Assert.Equal(0, rt.GetGlobal<int>("Old"));
        Assert.Equal(200, rt.GetGlobal<int>("New"));

        // Each writer saw 0 → 100 in its own view.
        var writes = report.Trace!.Happenings.Where(h => h.Variable == "Score").ToList();
        Assert.Equal(2, writes.Count);
        Assert.All(writes, h => { Assert.Equal(0, h.Old); Assert.Equal(100, h.New); });
        Assert.Equal(["HitA", "HitB"], writes.Select(h => h.Writer));
        var settled = Assert.Single(report.Trace.Settled, s => s.Variable == "Score");
        Assert.Equal(["add", "add"], settled.Contributions.Select(c => c.Kind));
        Assert.False(settled.Conflict);
    }

    [Fact]
    public void WritingTheSameValueFiresOnSetButNotOnChange()
    {
        using var rt = Run.Start("int X = 5;", "int SetRuns = 0;", "int ChangeRuns = 0;",
            "void Writer(Written<float> DeltaTime) { X = 5; }",
            "void OnSet(Written<int> X) { SetRuns += 1; }",
            "void OnChange(int X) { ChangeRuns += 1; }");
        rt.Frame();
        Assert.Equal(2, rt.GetGlobal<int>("SetRuns"));    // the initializer's write, then Writer's
        Assert.Equal(1, rt.GetGlobal<int>("ChangeRuns")); // coming into existence is a change
        rt.Frames(5);
        Assert.Equal(7, rt.GetGlobal<int>("SetRuns"));
        Assert.Equal(1, rt.GetGlobal<int>("ChangeRuns"));
    }

    [Fact]
    public void AValueThatComesBackWithinAnInstantDoesNotChange()
    {
        using var rt = Run.Start("int X = 3;", "int SetRuns = 0;", "int ChangeRuns = 0;",
            "void Wobble(bool KeySpace) { if (!KeySpace) return; X = 4; X = 3; }",
            "void OnSet(Written<int> X) { SetRuns += 1; }",
            "void OnChange(int X) { ChangeRuns += 1; }");
        rt.Frames(2);
        var setRuns = rt.GetGlobal<int>("SetRuns");
        var changeRuns = rt.GetGlobal<int>("ChangeRuns");
        rt.Frame(Key.Space);
        Assert.Equal(setRuns + 2, rt.GetGlobal<int>("SetRuns"));
        Assert.Equal(changeRuns, rt.GetGlobal<int>("ChangeRuns"));
        Assert.Equal(3, rt.GetGlobal<int>("X"));
    }

    [Fact]
    public void ReadsSeeTheStartSnapshotAndTriggerParametersSeeTheSettledValue()
    {
        using var rt = Run.Start("int X = 0;", "int SeenByRead = -1;", "int SeenByTrigger = -1;",
            "void Writer(Written<float> DeltaTime) { X = (int)FrameCount + 10; }",
            "void Reader(Written<float> DeltaTime) { SeenByRead = X; }",
            "void Reacts(int X) { SeenByTrigger = X; }");
        rt.Frames(3); // instants 0, 1, 2
        Assert.Equal(12, rt.GetGlobal<int>("X"));
        Assert.Equal(11, rt.GetGlobal<int>("SeenByRead"));
        Assert.Equal(12, rt.GetGlobal<int>("SeenByTrigger"));
    }

    [Fact]
    public void AFunctionSeesItsOwnWrites()
    {
        using var rt = Run.Start("int X = 1;", "int Y = 0;",
            "void Twice(Written<float> DeltaTime) { X = X * 2; Y = X; }");
        rt.Frames(3);
        Assert.Equal(8, rt.GetGlobal<int>("X"));
        Assert.Equal(8, rt.GetGlobal<int>("Y"));
    }

    [Fact]
    public void SpawnedComponentsFireInTheNextInstant()
    {
        using var rt = Run.Start("Component<int> Hp;", "int SetRuns = 0;", "int ChangeRuns = 0;", "long SetFrame = -1;", "long ChangeFrame = -1;",
            "void Spawner(bool KeySpace) { if (!KeySpace) return; var e = Spawn(); Hp[e] = 5; }",
            "void OnHpSet(Entity e, Written<int> Hp) { SetRuns += 1; SetFrame = FrameCount; }",
            "void OnHpChange(Entity e, Changed<int> Hp) { ChangeRuns += 1; ChangeFrame = FrameCount; }");
        rt.Frame();
        rt.Frame(Key.Space); // instant 1 spawns
        Assert.Equal(0, rt.GetGlobal<int>("SetRuns"));
        rt.Frame();          // instant 2: the component counts as written and changed
        Assert.Equal(1, rt.GetGlobal<int>("SetRuns"));
        Assert.Equal(1, rt.GetGlobal<int>("ChangeRuns"));
        Assert.Equal(2L, rt.GetGlobal<long>("SetFrame"));
        Assert.Equal(2L, rt.GetGlobal<long>("ChangeFrame"));
        rt.Frames(3);
        Assert.Equal(1, rt.GetGlobal<int>("SetRuns"));
    }

    [Fact]
    public void ComponentTriggersRunPerEntity()
    {
        using var rt = Run.Start("Component<int> Hp;", "Component<bool> Dead;", "int Deaths = 0;",
            "void Spawner(Written<bool> Started) { for (var i = 0; i < 3; i++) { var e = Spawn(); Hp[e] = i; } }",
            "void Damage(bool KeySpace, Entity e, ref int Hp) { if (KeySpace) Hp -= 1; }",
            "void Die(Entity e, int Hp) { if (Hp < 0) Dead[e] = true; }",
            "void Count(Entity e, Written<bool> Dead) { Deaths += 1; }");
        rt.Frames(2);
        rt.Frame(Key.Space); // entity 0's Hp goes to -1
        Assert.Equal(1, rt.GetGlobal<int>("Deaths"));
        rt.Frame();
        rt.Frame(Key.Space); // entity 1's Hp goes to -1 (and entity 0 to -2: a change, so Dead is written again)
        Assert.Equal(3, rt.GetGlobal<int>("Deaths"));
    }

    [Fact]
    public void FirstInstantFiresInitializersOnceAndReloadDoesNotRefire()
    {
        using var rt = Run.Start("int Score = 0;", "int Runs = 0;", "void Count(int Score) { Runs += 1; }");
        rt.Frames(3);
        Assert.Equal(1, rt.GetGlobal<int>("Runs"));

        rt.RequestSwap(Run.Compile("int Score = 0;", "int Runs = 0;", "int Extra = 7;", "int ExtraRuns = 0;",
            "void Count(int Score) { Runs += 1; }", "void CountExtra(int Extra) { ExtraRuns += 1; }"));
        rt.Frames(3);
        Assert.Equal(1, rt.GetGlobal<int>("Runs"));
        Assert.Equal(1, rt.GetGlobal<int>("ExtraRuns"));
    }

    [Fact]
    public void StartedIsSetInTheFirstInstant()
    {
        using var rt = Run.Start("int Setups = 0;", "bool Seen = false;",
            "void Setup(Written<bool> Started) { Setups += 1; Seen = Started.Value; }");
        Assert.False(rt.Started);
        rt.Frames(4);
        Assert.Equal(1, rt.GetGlobal<int>("Setups"));
        Assert.True(rt.GetGlobal<bool>("Seen"));
    }

    [Fact]
    public void ResultsDoNotDependOnTheTiebreak()
    {
        var source = ProgramSource.FromDirectory(Demo.Directory);
        var script = InputScript.Parse("""
            [{"frame": 3, "pressed": ["Space"]}, {"frame": 10, "down": ["Left", "Up"]}, {"frame": 60, "down": ["Right"]},
             {"frame": 90, "down": []}, {"frame": 95, "pressed": ["Space"]}, {"frame": 120, "pressed": ["Space"]}]
            """);
        string RunWith(bool reverse)
        {
            var compiled = Ripple.Compiler.ProgramCompiler.Compile(source).Program!;
            using var rt = new RippleRuntime(compiled, new RuntimeOptions { ReverseTiebreak = reverse, ThrowOnListenerError = true });
            for (var f = 0; f < 400; f++) rt.RunFrame(script.StateFor(f));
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
        var sb = new System.Text.StringBuilder();
        foreach (var (name, slot) in rt.State.Globals.OrderBy(g => g.Key, StringComparer.Ordinal))
            sb.Append(name).Append('=').Append(StateJson.Serialize(slot.Cell.Committed)).AppendLine();
        foreach (var (name, slot) in rt.State.Tables.OrderBy(t => t.Key, StringComparer.Ordinal))
            sb.Append(name).Append(':').AppendJoin(',', slot.Table.Live.Values.Select(StateJson.Serialize).Order(StringComparer.Ordinal)).AppendLine();
        return sb.Append(rt.Entities.Live.Count).ToString();
    }

    [Fact]
    public void SameSeedAndInputGiveIdenticalState()
    {
        var source = ProgramSource.FromDirectory(Demo.Directory);
        var script = InputScript.Parse("""[{"frame": 5, "pressed": ["Space"]}, {"frame": 20, "down": ["Up"]}, {"frame": 50, "down": []}]""");
        string RunWith(long seed)
        {
            var compiled = Ripple.Compiler.ProgramCompiler.Compile(source).Program!;
            using var rt = new RippleRuntime(compiled, new RuntimeOptions { RunSeed = seed, ThrowOnListenerError = true });
            for (var f = 0; f < 300; f++) rt.RunFrame(script.StateFor(f));
            return StateJson.Dump(rt);
        }
        Assert.Equal(RunWith(42), RunWith(42));
        Assert.NotEqual(RunWith(42), RunWith(43));
    }

    [Fact]
    public void FeedbackLoopsAreDeferredToTheNextInstant()
    {
        var program = new[]
        {
            "int X = 0;", "int Y = 0;",
            "void Kick(bool KeySpace) { if (KeySpace) X += 1; }",
            "void Follow(int X) { Y = X + 1; }",
            "void Back(int Y) { if (Y < 5) X += 1; }",
        };
        var analysis = Fixture.Analyze(program);
        var info = analysis.AssertDiagnostic(Codes.DeferredTrigger);
        Assert.Equal(Severity.Info, info.Severity);
        Assert.Single(analysis.Listeners.Values.SelectMany(l => l.Triggers), t => t.Deferred);

        using var rt = Run.Start(program);
        rt.Frame();
        rt.Frame(Key.Space);
        rt.Frames(10);
        Assert.Equal(5, rt.GetGlobal<int>("Y"));
        Assert.Equal(4, rt.GetGlobal<int>("X"));
    }

    [Fact]
    public void SetConflictsAreRecordedAndTheLastSetterWins()
    {
        using var rt = Run.Start(new RuntimeOptions(), "int Target = 0;", "int Seen = 0;",
            "void Alpha(Written<float> DeltaTime) { Target = 1; }",
            "void Beta(Written<long> FrameCount) { Target = 2; }",
            "void Watch(int Target) { Seen = Target; }");
        var report = rt.Frame();
        Assert.Equal(2, rt.GetGlobal<int>("Target")); // Beta runs after Alpha (by name)
        Assert.Contains("Target", report.Trace!.Conflicts);
        var d = Assert.Single(rt.RuntimeDiagnostics, d => d.Code == Codes.SetConflictAtRuntime);
        Assert.Contains("Alpha", d.Message);
        Assert.Contains("Beta", d.Message);
    }

    [Fact]
    public void HappeningsOnlyVariablesMayHaveManySetters()
    {
        using var rt = Run.Start(new RuntimeOptions(), "int Ping = 0;", "int Pings = 0;",
            "void Alpha(Written<float> DeltaTime) { Ping = 1; }",
            "void Beta(Written<float> DeltaTime) { Ping = 2; }",
            "void Count(Written<int> Ping) { Pings += 1; }");
        var report = rt.Frame();
        Assert.Empty(report.Trace!.Conflicts);
        Assert.Equal(3, rt.GetGlobal<int>("Pings")); // the initializer, Alpha and Beta
        Assert.DoesNotContain(rt.RuntimeDiagnostics, d => d.Code == Codes.SetConflictAtRuntime);
    }

    [Fact]
    public void InputsAreWorldVariables()
    {
        using var rt = Run.Start("float T = 0;", "long F = 0;", "int W = 0;", "int LeftChanges = 0;",
            "void Clock(Written<float> DeltaTime) { T = Time; F = FrameCount; W = ScreenWidth; }",
            "void OnLeft(bool KeyLeft) { LeftChanges += 1; }");
        rt.Frames(3);
        Assert.Equal(2L, rt.GetGlobal<long>("F"));
        Assert.Equal(3 / 60f, rt.GetGlobal<float>("T"), 5);
        Assert.Equal(800, rt.GetGlobal<int>("W"));
        rt.Frame(Key.Left);
        rt.Frame(Key.Left);
        rt.Frame();
        Assert.Equal(2, rt.GetGlobal<int>("LeftChanges")); // pressed, released
    }

    [Fact]
    public void ScreenIsTheSettledDrawListOfTheInstant()
    {
        using var rt = Run.Start(
            "void A(Written<float> DeltaTime) { Screen += Circle(new Vector2(1, 1), 2, Color.Red); }",
            "void B(Written<float> DeltaTime) { Screen += Line(Vector2.Zero, Vector2.One, Color.Blue) ; Screen += Text(\"hi\", 0, 0, 10, Color.White); }");
        rt.Frames(2);
        var screen = rt.Screen.Value;
        Assert.Equal(3, screen.Count); // reset every instant, then each function's commands in schedule order
        Assert.IsType<CircleCommand>(screen[0]);
        Assert.IsType<LineCommand>(screen[1]);
        Assert.IsType<TextCommand>(screen[2]);
    }

    [Fact]
    public void StructMemberWritesUpdateState()
    {
        using var rt = Run.Start("Vector2 Pos = new Vector2(1, 2);",
            "void Move(Written<float> DeltaTime) { Pos.X = 7; }");
        rt.Frame();
        Assert.Equal(new System.Numerics.Vector2(7, 2), rt.GetGlobal<System.Numerics.Vector2>("Pos"));
    }

    [Fact]
    public void RecordGlobalsAndHelpersWork()
    {
        using var rt = Run.Start("record Stats(int Kills, float Accuracy);", "Stats Current = new Stats(0, 1f);",
            "Stats AddKill(Stats s) => s with { Kills = s.Kills + 1 };",
            "void Tick(bool KeyK) { if (KeyK) Current = AddKill(Current); }");
        rt.Frame(Key.K);
        rt.Frame();
        rt.Frame(Key.K);
        Assert.Contains("\"Kills\":2", StateJson.Serialize(rt.GetGlobal("Current")));
    }

    [Fact]
    public void FunctionErrorsAreReportedAndDoNotStopTheInstant()
    {
        using var rt = Run.Start(new RuntimeOptions(), "int Divisor = 0;", "int Result = 0;", "int Other = 0;",
            "void Divide(Written<float> DeltaTime) { Result = 10 / Divisor; }",
            "void Fine(Written<float> DeltaTime) { Other = (int)FrameCount + 1; }");
        rt.Frames(2);
        Assert.Equal(2, rt.GetGlobal<int>("Other"));
        var d = Assert.Single(rt.RuntimeDiagnostics);
        Assert.Equal(Codes.RuntimeError, d.Code);
        Assert.Contains("DivideByZeroException", d.Message);
        Assert.Equal("Divide", d.Fragment);
    }

    [Fact]
    public void HostEditsCountAsWrittenAndChangedInTheNextInstant()
    {
        using var rt = Run.Start("int Input = 1;", "int Output = 0;",
            "void Double(int Input) { Output = Input * 2; }");
        rt.Frames(3);
        Assert.Equal(2, rt.GetGlobal<int>("Output"));
        rt.SetGlobal("Input", 5);
        var report = rt.Frame();
        Assert.Contains("Double", report.Ran);
        Assert.Equal(10, rt.GetGlobal<int>("Output"));
        Assert.DoesNotContain("Double", rt.Frame().Ran);
    }
}
