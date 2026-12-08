using Ripple.Core;
using static Ripple.Tests.Fixture;

namespace Ripple.Tests;

/// <summary>Every trigger, read, write and spawn-init edge carries the source lines behind it.</summary>
public class LocationTests
{
    private const string Score = "int Score = 0;";
    private const string Lives = "int Lives = 3;";
    private const string Position = "Component<Vector2> Position;";
    private const string Velocity = "Component<Vector2> Velocity;";

    private static IReadOnlyList<SourceLocation> Locations(ProgramAnalysis a, string from, string to, string kind)
    {
        GraphEdge? edge = a.Graph.Edges.SingleOrDefault(e => e.From == from && e.To == to && e.Kind == kind);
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
        ProgramAnalysis a = Analyze(Score, Lives, "void On(Written<float> DeltaTime)\n{\n    int x = 1;\n    Lives = Score + x;\n}");
        AssertAt(Locations(a, "on Written DeltaTime", "Lives", EdgeKinds.Write), "on Written DeltaTime", 4, "Lives = Score + x;");
        SourceLocation read = Assert.Single(Locations(a, "Score", "on Written DeltaTime", EdgeKinds.Read));
        Assert.Equal((4, 13), (read.Line, read.Column));
    }

    [Fact]
    public void TriggerParametersAreTheirEdgesLocation()
    {
        ProgramAnalysis a = Analyze(Score, Lives, "void On(Written<int> Score)\n{\n    Lives = 1;\n}", "void On(int Lives) { }");
        AssertAt(Locations(a, "Score", "on Written Score", EdgeKinds.Trigger), "on Written Score", 1, "void On(Written<int> Score)");
        AssertAt(Locations(a, "Lives", "on Lives", EdgeKinds.Trigger), "on Lives", 1, "void On(int Lives) { }");
    }

    [Fact]
    public void AnAddIsAWriteOnly()
    {
        ProgramAnalysis a = Analyze(Score, "void On(Written<float> DeltaTime)\n{\n    Score += 100;\n}");
        AssertAt(Locations(a, "on Written DeltaTime", "Score", EdgeKinds.Write), "on Written DeltaTime", 3, "Score += 100;");
        Assert.DoesNotContain(a.Graph.Edges, e => e.Kind == EdgeKinds.Read && e.From == "Score");
    }

    [Fact]
    public void Increment()
    {
        ProgramAnalysis a = Analyze(Score, "void On(Written<float> DeltaTime)\n{\n    if (Score < 10)\n        Score++;\n}");
        AssertAt(Locations(a, "Score", "on Written DeltaTime", EdgeKinds.Read), "on Written DeltaTime", 3, "if (Score < 10)");
        Assert.Equal(4, Assert.Single(Locations(a, "on Written DeltaTime", "Score", EdgeKinds.Write)).Line);
    }

    [Fact]
    public void StructMemberAssignment()
    {
        ProgramAnalysis a = Analyze("Vector2 ShipPos = Vector2.Zero;", "void On(Written<float> DeltaTime)\n{\n    ShipPos.X = 3;\n}");
        AssertAt(Locations(a, "on Written DeltaTime", "ShipPos", EdgeKinds.Write), "on Written DeltaTime", 3, "ShipPos.X = 3;");
    }

    [Fact]
    public void ComponentIndexer()
    {
        ProgramAnalysis a = Analyze(Position, Velocity, "Entity Target = default;",
            "void On(Written<float> DeltaTime)\n{\n    Vector2 v = Velocity[Target];\n    Position[Target] = v;\n}");
        AssertAt(Locations(a, "Velocity", "on Written DeltaTime", EdgeKinds.Read), "on Written DeltaTime", 3, "Vector2 v = Velocity[Target];");
        AssertAt(Locations(a, "on Written DeltaTime", "Position", EdgeKinds.Write), "on Written DeltaTime", 4, "Position[Target] = v;");
    }

    [Fact]
    public void ForeachAndLinq()
    {
        ProgramAnalysis a = Analyze(Position, Score,
            "void On(Written<float> DeltaTime)\n{\n    int n = 0;\n    foreach ((Entity e, Vector2 p) in Position) n++;\n    Score = n + Position.Count(p => p.Value.X > 0);\n}");
        IReadOnlyList<SourceLocation> reads = Locations(a, "Position", "on Written DeltaTime", EdgeKinds.Read);
        AssertAt(reads, "on Written DeltaTime", 4, "foreach ((Entity e, Vector2 p) in Position) n++;");
        AssertAt(reads, "on Written DeltaTime", 5, "Score = n + Position.Count(p => p.Value.X > 0);");
    }

    [Fact]
    public void SpawnInitializationHasItsOwnEdge()
    {
        ProgramAnalysis a = Analyze(Position, Velocity,
            "void On(bool KeySpace)\n{\n    Entity e = Spawn();\n    Position[e] = Vector2.One;\n}",
            "void On(bool KeyM)\n{\n    Entity e = Spawn();\n    Velocity[e] = Vector2.One;\n    foreach ((Entity old, Vector2 v) in Velocity) Velocity[old] = v;\n}");
        SourceLocation init = Assert.Single(Locations(a, "on KeySpace", "Position", EdgeKinds.SpawnInit));
        Assert.Equal(4, init.Line);

        // A function that also writes existing entities: a real write: its write edge points at the line that writes an existing entity.
        IReadOnlyList<SourceLocation> mixed = Locations(a, "on KeyM", "Velocity", EdgeKinds.Write);
        Assert.Contains(mixed, l => l.Line == 5 && l.SpawnInit is null);
    }

    [Fact]
    public void LambdasAndLocalFunctions()
    {
        ProgramAnalysis a = Analyze(Score, Lives,
            "void On(Written<float> DeltaTime)\n{\n    Func<int> get = () => Lives;\n    int Twice() => Lives * 2;\n    Score = get() + Twice();\n}");
        IReadOnlyList<SourceLocation> reads = Locations(a, "Lives", "on Written DeltaTime", EdgeKinds.Read);
        AssertAt(reads, "on Written DeltaTime", 3, "Func<int> get = () => Lives;");
        AssertAt(reads, "on Written DeltaTime", 4, "int Twice() => Lives * 2;");
    }

    [Fact]
    public void IterationParameters()
    {
        ProgramAnalysis a = Analyze(Position, Velocity,
            "void On(Written<float> DeltaTime, in Vector2 Position,\n            ref Vector2 Velocity)\n{\n    if (Position.X < 0) Velocity = -Velocity;\n}");
        AssertAt(Locations(a, "Position", "on Written DeltaTime per Position Velocity", EdgeKinds.Read), "on Written DeltaTime per Position Velocity", 1, "void On(Written<float> DeltaTime, in Vector2 Position,");
        AssertAt(Locations(a, "Velocity", "on Written DeltaTime per Position Velocity", EdgeKinds.Read), "on Written DeltaTime per Position Velocity", 2, "ref Vector2 Velocity)");
        AssertAt(Locations(a, "on Written DeltaTime per Position Velocity", "Velocity", EdgeKinds.Write), "on Written DeltaTime per Position Velocity", 4, "if (Position.X < 0) Velocity = -Velocity;");
    }

    [Fact]
    public void InputsInFunctions()
    {
        ProgramAnalysis a = Analyze(Position, "float Half(float x) => x / 2;",
            "void On(bool KeySpace, ref Vector2 Position)\n{\n    Position.X = Half(Time);\n}");
        AssertAt(Locations(a, "Time", "on KeySpace per Position", EdgeKinds.Read), "on KeySpace per Position", 3, "Position.X = Half(Time);");
    }

    [Fact]
    public void EveryEdgeInTheDemoHasLocations()
    {
        ProgramAnalysis a = Demo.Analyze();
        foreach (GraphEdge e in a.Graph.Edges)
            Assert.True(e.Locations is { Count: > 0 }, $"{e.Kind} edge {e.From} -> {e.To} has no locations");
    }
}
