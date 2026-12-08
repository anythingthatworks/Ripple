using System.Collections.Immutable;
using Ripple.Builtins;
using Ripple.Core;
using Ripple.Runtime;
using Xunit;
using static Ripple.Tests.Fixture;

namespace Ripple.Tests;

/// <summary>Programs declare their own inputs and outputs; rising triggers; the long change log.</summary>
public class HostIoTests
{
    private const string Tick = "Written<float> DeltaTime";

    private sealed record HostPoint(int X, string Name);

    private static FrameReport? Step(RippleRuntime rt, Action? inputs = null) =>
        rt.Advance(() => { inputs?.Invoke(); return InputState.Empty; }, scaled: false);

    [Fact]
    public void InputsAndOutputsAreDeclaredByTheProgram()
    {
        ProgramAnalysis a = Analyze("[Input] int Speed = 0;", "[Output] int Double => Speed * 2;", "int Seen = 0;", "void Watch(int Speed) { Seen = Speed; }");
        a.AssertClean();
        Assert.Equal("input", a.Graph.Node("Speed")!.World);
        Assert.Equal("output", a.Graph.Node("Double")!.World);
        using RippleRuntime rt = Run.Start("[Input] int Speed = 0;", "[Output] int Double => Speed * 2;");
        Assert.Equal(["Speed"], rt.Inputs);
        Assert.Equal(["Double"], rt.Outputs);
    }

    [Fact]
    public void TheProgramCannotWriteAnInput()
    {
        ProgramAnalysis a = Analyze("[Input] int Speed = 0;", $"void On({Tick}) {{ Speed = 3; }}");
        a.AssertDiagnostic(Codes.InputWritten);
    }

    [Fact]
    public void AHostInputTriggersReactionsIsRecordedAndEqualValuesAreNotWrites()
    {
        using RippleRuntime rt = Run.Start("[Input] int Speed = 0;", "int Runs = 0;", "void Watch(Written<int> Speed) { Runs += 1; }");
        Step(rt); // the first instant counts every initial value as a write
        int start = rt.GetGlobal<int>("Runs");
        Step(rt, () => rt.SetInput("Speed", 5));
        Step(rt);
        Assert.Equal(start + 1, rt.GetGlobal<int>("Runs"));
        Step(rt, () => rt.SetInput("Speed", 5)); // the same value: not a write
        Step(rt);
        Assert.Equal(start + 1, rt.GetGlobal<int>("Runs"));
        Assert.Contains(rt.Changes.Of("Speed"), c => c.By == "host" && Equals(c.Value, 5));
        Assert.Throws<InvalidOperationException>(() => rt.SetInput("Runs", 1)); // not an input
    }

    [Fact]
    public void AHostValueOfTheSameShapeIsConvertedBothWays()
    {
        using RippleRuntime rt = Run.Start("record Point(int X, string Name);", "[Input] Point In = new(0, \"\");", "[Output] Point Out => new(In.X * 2, In.Name + \"!\");");
        Step(rt, () => rt.SetInput("In", new HostPoint(21, "hi")));
        Step(rt);
        Assert.Equal(new HostPoint(42, "hi!"), rt.GetAs<HostPoint>("Out"));
    }

    [Fact]
    public void AHostWriteRecomputesOnlyTheDefinitionsThatDependOnIt()
    {
        // Fresh builds a new array every time it is computed, so it never compares equal to its last value: recomputing it
        // on an unrelated host write would look like a change and run Seen.
        using RippleRuntime rt = Run.Start("[Input] int Speed = 0;", "int Base = 1;", "ImmutableArray<int> Fresh => ImmutableArray.Create(Base, 2);",
            "int Changes = 0;", "void Seen(ImmutableArray<int> Fresh) { Changes += 1; }");
        Step(rt);
        int before = rt.GetGlobal<int>("Changes");
        for (int i = 1; i <= 5; i++) Step(rt, () => rt.SetInput("Speed", i));
        Assert.Equal(before, rt.GetGlobal<int>("Changes"));
    }

    [Fact]
    public void RisingRunsOnlyWhenTheVariableBecomesTrue()
    {
        using RippleRuntime rt = Run.Start("int N = 0;", $"void Count({Tick}) {{ N += 1; }}", "bool Even => N % 2 == 0;",
            "int Rises = 0;", "void Up(Rising Even) { Rises += 1; }", "int Flips = 0;", "void Any(bool Even) { Flips += 1; }");
        rt.Frames(10);
        int rises = rt.GetGlobal<int>("Rises");
        int flips = rt.GetGlobal<int>("Flips");
        Assert.InRange(rises, 4, 6);
        Assert.InRange(flips, 9, 11); // a change trigger runs on both edges
    }

    [Fact]
    public void ReactionsRisingOnDifferentValuesOfOneVariableAreNotASetConflict()
    {
        string[] phases = ["int Phase = 0;", "bool A => Phase == 0;", "bool B => Phase == 1;", "int X = 0;", "void Read(int X) { }"];
        Analyze([.. phases, "void OnA(Rising A) { X = 1; }", "void OnB(Rising B) { X = 2; }"]).AssertClean();
        Analyze([.. phases, "void OnA(bool A) { X = 1; }", "void OnB(bool B) { X = 2; }"]).AssertDiagnostic(Codes.SetConflict);
        Analyze([.. phases.Take(2), "bool B => Phase >= 1;", .. phases.Skip(3), "void OnA(Rising A) { X = 1; }", "void OnB(Rising B) { X = 2; }"])
            .AssertDiagnostic(Codes.SetConflict); // not an equality: no proof they are apart
    }

    [Fact]
    public void LivePlayPausesOnTheFrameAWatchBecomesTrue()
    {
        using RippleRuntime rt = Run.Start("int N = 0;", $"void Count({Tick}) {{ N += 1; }}", "[Watch] bool Big => N >= 5;");
        int ran = 0;
        while (!rt.Paused && ran < 50) { if (Step(rt) is not null) ran++; }
        Assert.True(rt.Paused);
        Assert.Equal("Big", rt.LastWatchHit!.Name);
        Assert.Equal(5, rt.GetGlobal<int>("N"));
        Assert.Null(rt.Advance(() => InputState.Empty, scaled: false)); // paused: no frame runs
        Analyze("int N = 0;", "[Watch] int Bad => N;").AssertDiagnostic(Codes.InvalidWatch);
    }

    [Fact]
    public void AViewIsDrawnOnlyWhenAskedNowOrAtARecordedFrame()
    {
        using RippleRuntime rt = Run.Start("int N = 0;", "Component<int> Dot;",
            $"void Count({Tick}) {{ N += 1; Entity e = Spawn(); Dot[e] = 1; }}", "[View] string Picture => $\"<svg><text>{N}</text></svg>\";"); // the spawns refresh definitions too
        for (int i = 0; i < 6; i++) Step(rt);
        Assert.Null(rt.GetGlobal<string>("Picture"));               // never computed while running
        Assert.Empty(rt.Changes.Of("Picture"));                     // and never in the history
        Assert.Equal("<svg><text>6</text></svg>", rt.EvaluateView("Picture"));
        Assert.Equal("<svg><text>3</text></svg>", rt.EvaluateView("Picture", 2)); // the end of frame 2
        Assert.Equal(6, rt.GetGlobal<int>("N"));                     // the present is put back
        Assert.Null(rt.EvaluateView("Nothing"));
        Analyze("int N = 0;", "[View] int Bad => N;").AssertDiagnostic(Codes.InvalidView);
        Assert.True(Analyze("int N = 0;", "[View] string V => \"\";").Graph.Node("V")!.View);
    }

    [Fact]
    public void ReplayingAFrameRecordsItsHelperCallsAndLeavesThePresentAlone()
    {
        using RippleRuntime rt = Run.Start("int N = 0;", "int Twice(int x) => Add(x, x);", "int Add(int a, int b) { if (a < 0) return 0; return a + b; }",
            "void Log(string s) { }", $"void Step({Tick}) {{ N = Twice(N + 1); Log(\"x\"); }}");
        for (int i = 0; i < 4; i++) Step(rt);
        int n = rt.GetGlobal<int>("N");
        long frame = rt.FrameCount;
        RippleRuntime.CallRecording rec = rt.RecordCalls(2)!;
        Assert.Equal(n, rt.GetGlobal<int>("N"));
        Assert.Equal(frame, rt.FrameCount);
        CallNode twice = Assert.Single(rec.Calls, c => c.Function == "Twice");
        Assert.Equal(twice.Index, Assert.Single(rec.Calls, c => c.Function == "Add").Parent);
        Assert.StartsWith("Step#", twice.Invocation);
        Assert.Equal("7", twice.Args); // N went 0, 2, 6: frame 2 starts at 6, plus 1
        Assert.Equal("14", twice.Result);
        Assert.Contains(rec.Calls, c => c.Function == "Log" && c.Args == "\"x\"");
        Assert.False(CallTrace.On);
    }

    [Fact]
    public void TheChangeLogKeepsEveryChangeWithItsWriterAndEntity()
    {
        using RippleRuntime rt = Run.Start("Component<int> Hp;", "int Spawned = 0;", "void Make(bool Started) { if (Started) { Entity e = Spawn(); Hp[e] = 10; } }",
            $"void Hurt({Tick}, ref int Hp) {{ Hp -= 1; }}");
        rt.Frames(6);
        int e = rt.EntitiesWith("Hp")[0].Id;
        IReadOnlyList<Change> changes = rt.Changes.Of("Hp", e);
        Assert.Equal("spawn", changes[0].By);
        Assert.True(changes.Count >= 4);
        Assert.All(changes.Skip(1), c => Assert.Equal("Hurt", c.By));
        Assert.Equal(changes.Select(c => c.Frame).Order(), changes.Select(c => c.Frame));
    }
}
