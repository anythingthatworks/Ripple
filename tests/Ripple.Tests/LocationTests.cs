using Ripple.Core;
using static Ripple.Tests.Fixture;

namespace Ripple.Tests;

/// <summary>N2: every read, write, previous-read and call edge carries the source lines behind it.</summary>
public class LocationTests
{
    private const string Score = "int Score = 0;";
    private const string Lives = "int Lives = 3;";
    private const string Position = "Component<Vector2> Position;";
    private const string Velocity = "Component<Vector2> Velocity;";

    private static IReadOnlyList<SourceLocation> Locations(ProgramAnalysis a, string from, string to, string kind)
    {
        var edge = a.Graph.Edges.SingleOrDefault(e => e.From == from && e.To == to && e.Kind == kind);
        Assert.True(edge is not null, $"No {kind} edge {from} -> {to}");
        Assert.NotNull(edge!.Locations);
        return edge.Locations!;
    }

    private static void AssertAt(IReadOnlyList<SourceLocation> locations, string fragment, int line, string text)
    {
        Assert.Contains(locations, l => l.Fragment == fragment && l.Line == line && l.Text == text);
    }

    [Fact]
    public void AssignmentAndRead()
    {
        var a = Analyze(Score, Lives, "void L()\n{\n    var x = 1;\n    Lives = Score + x;\n}");
        AssertAt(Locations(a, "L", "Lives", EdgeKinds.Write), "L", 4, "Lives = Score + x;");
        var read = Assert.Single(Locations(a, "Score", "L", EdgeKinds.Read));
        Assert.Equal((4, 13), (read.Line, read.Column));
    }

    [Fact]
    public void CompoundAssignmentIsBothReadAndWriteOnTheSameLine()
    {
        var a = Analyze(Score, "void L()\n{\n    Score += 100;\n}");
        AssertAt(Locations(a, "L", "Score", EdgeKinds.Write), "L", 3, "Score += 100;");
        AssertAt(Locations(a, "Score", "L", EdgeKinds.Read), "L", 3, "Score += 100;");
    }

    [Fact]
    public void Increment()
    {
        var a = Analyze(Score, "void L()\n{\n    if (Score < 10)\n        Score++;\n}");
        var reads = Locations(a, "Score", "L", EdgeKinds.Read);
        AssertAt(reads, "L", 3, "if (Score < 10)");
        AssertAt(reads, "L", 4, "Score++;");
        Assert.Equal(4, Assert.Single(Locations(a, "L", "Score", EdgeKinds.Write)).Line);
    }

    [Fact]
    public void StructMemberAssignment()
    {
        var a = Analyze("Vector2 ShipPos = Vector2.Zero;", "void L()\n{\n    ShipPos.X = 3;\n}");
        AssertAt(Locations(a, "L", "ShipPos", EdgeKinds.Write), "L", 3, "ShipPos.X = 3;");
    }

    [Fact]
    public void RefAndOutArguments()
    {
        var a = Analyze(Score, Lives,
            "void Bump(ref int x) { x++; }",
            "bool Produce(out int x) { x = 1; return true; }",
            "void L()\n{\n    Bump(ref Score);\n    Produce(out Lives);\n}");
        AssertAt(Locations(a, "Score", "L", EdgeKinds.Read), "L", 3, "Bump(ref Score);");
        AssertAt(Locations(a, "L", "Score", EdgeKinds.Write), "L", 3, "Bump(ref Score);");
        AssertAt(Locations(a, "L", "Lives", EdgeKinds.Write), "L", 4, "Produce(out Lives);");
        AssertAt(Locations(a, "L", "Bump", EdgeKinds.Call), "L", 3, "Bump(ref Score);");
    }

    [Fact]
    public void ComponentIndexer()
    {
        var a = Analyze(Position, Velocity, "Entity Target = default;",
            "void L()\n{\n    var v = Velocity[Target];\n    Position[Target] = v;\n}");
        AssertAt(Locations(a, "Velocity", "L", EdgeKinds.Read), "L", 3, "var v = Velocity[Target];");
        AssertAt(Locations(a, "L", "Position", EdgeKinds.Write), "L", 4, "Position[Target] = v;");
    }

    [Fact]
    public void ForeachAndLinq()
    {
        var a = Analyze(Position, Score,
            "void L()\n{\n    var n = 0;\n    foreach (var (e, p) in Position) n++;\n    Score = n + Position.Count(p => p.Value.X > 0);\n}");
        var reads = Locations(a, "Position", "L", EdgeKinds.Read);
        AssertAt(reads, "L", 4, "foreach (var (e, p) in Position) n++;");
        AssertAt(reads, "L", 5, "Score = n + Position.Count(p => p.Value.X > 0);");
    }

    [Fact]
    public void EmitAndEnumerateEvents()
    {
        var a = Analyze(Score, "record Hit(int Points);", "Event<Hit> Hits;",
            "void Emitter()\n{\n    Hits.Emit(new Hit(5));\n}",
            "void Receiver()\n{\n    foreach (var h in Hits)\n        Score += h.Points;\n}");
        AssertAt(Locations(a, "Emitter", "Hits", EdgeKinds.Write), "Emitter", 3, "Hits.Emit(new Hit(5));");
        AssertAt(Locations(a, "Hits", "Receiver", EdgeKinds.Read), "Receiver", 3, "foreach (var h in Hits)");
    }

    [Fact]
    public void SpawnInitializationIsTagged()
    {
        var a = Analyze(Position, Velocity,
            "void Make()\n{\n    var e = Spawn();\n    Position[e] = Vector2.One;\n}",
            "void Move(ref Vector2 Velocity) { Velocity *= 0.5f; }",
            "void Mixed()\n{\n    var e = Spawn();\n    Velocity[e] = Vector2.One;\n    foreach (var (old, v) in Velocity) Velocity[old] = v;\n}");
        var init = Assert.Single(Locations(a, "Make", "Position", EdgeKinds.Write));
        Assert.Equal((4, true), (init.Line, init.SpawnInit));
        Assert.Contains(Locations(a, "Make", "Entities", EdgeKinds.Write), l => l.Line == 3);

        // A listener that also writes existing entities: each line is tagged on its own.
        var mixed = Locations(a, "Mixed", "Velocity", EdgeKinds.Write);
        Assert.Contains(mixed, l => l.Line == 4 && l.SpawnInit == true);
        Assert.Contains(mixed, l => l.Line == 5 && l.SpawnInit is null);
    }

    [Fact]
    public void LambdasAndLocalFunctions()
    {
        var a = Analyze(Score, Lives,
            "void L()\n{\n    Func<int> get = () => Lives;\n    int Twice() => Lives * 2;\n    Score = get() + Twice();\n}");
        var reads = Locations(a, "Lives", "L", EdgeKinds.Read);
        AssertAt(reads, "L", 3, "Func<int> get = () => Lives;");
        AssertAt(reads, "L", 4, "int Twice() => Lives * 2;");
    }

    [Fact]
    public void PreviousCallsAndParameters()
    {
        var a = Analyze(Score, Lives, Position, Velocity,
            "void L()\n{\n    Lives = Previous(Score);\n}",
            "void Bounce([Previous] in Vector2 Position,\n            ref Vector2 Velocity)\n{\n    if (Position.X < 0) Velocity = -Velocity;\n}");
        AssertAt(Locations(a, "Score", "L", EdgeKinds.PreviousRead), "L", 3, "Lives = Previous(Score);");
        AssertAt(Locations(a, "Position", "Bounce", EdgeKinds.PreviousRead), "Bounce", 1, "void Bounce([Previous] in Vector2 Position,");
        AssertAt(Locations(a, "Velocity", "Bounce", EdgeKinds.Read), "Bounce", 2, "ref Vector2 Velocity)");
        AssertAt(Locations(a, "Bounce", "Velocity", EdgeKinds.Write), "Bounce", 2, "ref Vector2 Velocity)");
    }

    [Fact]
    public void BuiltinsAndHelperCallsInHelpers()
    {
        var a = Analyze(Position,
            "float Half(float x) => x / 2;",
            "float Quarter(float x) => Half(Half(x));",
            "void L(ref Vector2 Position)\n{\n    Position.X = Quarter(DeltaTime);\n}");
        AssertAt(Locations(a, "DeltaTime", "L", EdgeKinds.Read), "L", 3, "Position.X = Quarter(DeltaTime);");
        AssertAt(Locations(a, "Quarter", "Half", EdgeKinds.Call), "Quarter", 1, "float Quarter(float x) => Half(Half(x));");
    }

    [Fact]
    public void EveryDataEdgeInTheDemoHasLocations()
    {
        var a = Demo.Analyze();
        foreach (var e in a.Graph.Edges)
            Assert.True(e.Locations is { Count: > 0 }, $"{e.Kind} edge {e.From} -> {e.To} has no locations");
    }
}
