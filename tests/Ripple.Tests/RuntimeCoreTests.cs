using Ripple.Builtins;
using Ripple.Runtime;

namespace Ripple.Tests;

/// <summary>M2: globals, ordering, triggering, determinism.</summary>
public class RuntimeCoreTests
{
    [Fact]
    public void ExecutionOrderMatchesTopology()
    {
        using var rt = Run.Start(
            "int A = 0;", "int B = 0;", "int C = 0;",
            "void Zeta() { A = (int)FrameCount + 1; }",
            "void Alpha() { B = A * 10; }",
            "void Mid() { C = B + A; }");
        var report = rt.Frame();
        Assert.Equal(["Zeta", "Alpha", "Mid"], report.Ran);
        // Values flow through the chain within a single frame.
        Assert.Equal(1, rt.GetGlobal<int>("A"));
        Assert.Equal(10, rt.GetGlobal<int>("B"));
        Assert.Equal(11, rt.GetGlobal<int>("C"));
        rt.Frame();
        Assert.Equal(22, rt.GetGlobal<int>("C"));
    }

    [Fact]
    public void ReactiveListenersSkipWhenInputsUnchanged()
    {
        using var rt = Run.Start("int Input = 1;", "int Output = 0;", "int Runs = 0;",
            "void Double() { Output = Input * 2; Runs++; }");
        Assert.Contains("Double", rt.Frame().Ran);      // frame 0: everything runs
        Assert.DoesNotContain("Double", rt.Frame().Ran);
        Assert.DoesNotContain("Double", rt.Frame().Ran);
        Assert.Equal(1, rt.GetGlobal<int>("Runs"));

        rt.SetGlobal("Input", 5);
        Assert.Contains("Double", rt.Frame().Ran);
        Assert.Equal(10, rt.GetGlobal<int>("Output"));
        Assert.Equal(2, rt.GetGlobal<int>("Runs"));
    }

    [Fact]
    public void ChangesEarlierInTheFrameTriggerLaterListeners()
    {
        using var rt = Run.Start("int Source = 0;", "int Sink = 0;",
            "void Producer() { if (Keys.Pressed(Key.Space)) Source++; }",
            "void Consumer() { Sink = Source * 3; }");
        rt.Frame();
        Assert.DoesNotContain("Consumer", rt.Frame().Ran);
        var report = rt.Frame(Key.Space);
        Assert.Equal(["Producer", "Consumer"], report.Ran);
        Assert.Equal(3, rt.GetGlobal<int>("Sink"));
        Assert.Contains("Source", report.Changed);
    }

    [Fact]
    public void EqualValueWritesDoNotTrigger()
    {
        using var rt = Run.Start("int X = 0;", "int Reactions = 0;",
            "void Writer() { if (DeltaTime > 0) X = 5; }",
            "void Reactor() { if (X >= 0) Reactions++; }");
        rt.Frame();                                    // frame 0: both run; X becomes 5
        Assert.Equal(1, rt.GetGlobal<int>("Reactions"));
        for (var i = 0; i < 10; i++)
        {
            var report = rt.Frame();
            Assert.Contains("Writer", report.Ran);     // reads DeltaTime: runs every frame
            Assert.DoesNotContain("Reactor", report.Ran);
            Assert.DoesNotContain("X", report.Changed);
        }
        Assert.Equal(1, rt.GetGlobal<int>("Reactions"));
    }

    [Fact]
    public void SelfWritesDoNotRetriggerTheWriter()
    {
        using var rt = Run.Start("int Counter = 0;", "bool Go = true;",
            "void Count() { if (Go) Counter++; }");
        rt.Frames(5);
        Assert.Equal(1, rt.GetGlobal<int>("Counter"));
    }

    [Fact]
    public void BuiltinsAreUpdatedEachFrame()
    {
        using var rt = Run.Start("float T = 0;", "long F = 0;", "int W = 0;",
            "void Clock() { T = Time; F = FrameCount; W = ScreenWidth; }");
        rt.Frames(3);
        Assert.Equal(2L, rt.GetGlobal<long>("F"));
        Assert.Equal(3 / 60f, rt.GetGlobal<float>("T"), 5);
        Assert.Equal(800, rt.GetGlobal<int>("W"));
    }

    [Fact]
    public void KeysTriggerOnlyWhenInputChanges()
    {
        using var rt = Run.Start("int Presses = 0;",
            "void OnKeys() { if (Keys.Down(Key.Left)) Presses++; }");
        rt.Frame();
        Assert.Contains("OnKeys", rt.Frame(Key.Left).Ran);
        Assert.Contains("OnKeys", rt.Frame(Key.Left).Ran);   // pressed -> held changes the state
        Assert.DoesNotContain("OnKeys", rt.Frame(Key.Left).Ran);
        Assert.Equal(2, rt.GetGlobal<int>("Presses"));
    }

    [Fact]
    public void SameSeedIsDeterministic_DifferentSeedDiffers()
    {
        string[] program = ["float R = 0;", "ImmutableList<float> History = ImmutableList<float>.Empty;",
            "void Roll() { R = Chaos(RunSeed, FrameCount) * DeltaTime; History = History.Add(ChaosRange(-5, 5, RunSeed, FrameCount, 2)); }"];
        string RunWith(long seed)
        {
            using var rt = Run.Start(new RuntimeOptions { RunSeed = seed, ThrowOnListenerError = true }, program);
            rt.Frames(30);
            return StateJson.Dump(rt);
        }
        Assert.Equal(RunWith(42), RunWith(42));
        Assert.NotEqual(RunWith(42), RunWith(43));
    }

    [Fact]
    public void StructMemberWritesAndRefArgumentsUpdateState()
    {
        using var rt = Run.Start("Vector2 Pos = new Vector2(1, 2);", "int N = 0;",
            "void Bump(ref int x) { x += 10; }",
            "void Move() { Pos.X = 7; Bump(ref N); }");
        rt.Frame();
        Assert.Equal(new System.Numerics.Vector2(7, 2), rt.GetGlobal<System.Numerics.Vector2>("Pos"));
        Assert.Equal(10, rt.GetGlobal<int>("N"));
    }

    [Fact]
    public void RecordGlobalsAndHelpersWork()
    {
        using var rt = Run.Start("record Stats(int Kills, float Accuracy);", "Stats Current = new Stats(0, 1f);",
            "Stats AddKill(Stats s) => s with { Kills = s.Kills + 1 };",
            "void Tick() { if (Keys.Pressed(Key.K)) Current = AddKill(Current); }");
        rt.Frame(Key.K);
        rt.Frame();
        rt.Frame(Key.K);
        Assert.Contains("\"Kills\":2", StateJson.Serialize(rt.GetGlobal("Current")));
    }

    [Fact]
    public void ListenerErrorsAreReportedAndDoNotStopTheFrame()
    {
        using var rt = Run.Start(new RuntimeOptions(), "int Divisor = 0;", "int Result = 0;", "int Other = 0;",
            "void Divide() { Result = 10 / Divisor; }",
            "void Fine() { Other = (int)FrameCount + 1; }");
        rt.Frames(2);
        Assert.Equal(2, rt.GetGlobal<int>("Other"));
        var d = Assert.Single(rt.RuntimeDiagnostics);
        Assert.Equal(Ripple.Core.Codes.RuntimeError, d.Code);
        Assert.Contains("DivideByZeroException", d.Message);
        Assert.Equal("Divide", d.Fragment);
    }
}
