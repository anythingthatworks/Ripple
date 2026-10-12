using Ripple.Core;
using static Ripple.Tests.Fixture;

namespace Ripple.Tests;

/// <summary>M1: one small fixture program per language rule.</summary>
public class AnalyzerTests
{
    private const string Score = "int Score = 0;";
    private const string Lives = "int Lives = 3;";
    private const string Position = "Component<Vector2> Position;";
    private const string Velocity = "Component<Vector2> Velocity;";

    // ------------------------------------------------------------------ read/write extraction

    [Fact]
    public void SimpleRead()
    {
        var a = Analyze(Score, Lives, "void L() { Lives = Score; }");
        a.AssertNoErrors();
        a.AssertEdges("L", reads: ["Score"], writes: ["Lives"]);
        Assert.True(a.HasEdge("Score", "L", EdgeKinds.Read));
        Assert.True(a.HasEdge("L", "Lives", EdgeKinds.Write));
    }

    [Fact]
    public void SimpleWrite()
    {
        var a = Analyze(Score, "void L() { Score = 5; }");
        a.AssertClean();
        a.AssertEdges("L", reads: [], writes: ["Score"]);
    }

    [Fact]
    public void CompoundAssignmentIsReadAndWrite()
    {
        var a = Analyze(Score, "void L() { Score += 100; }");
        a.AssertClean();
        a.AssertEdges("L", reads: ["Score"], writes: ["Score"]);
    }

    [Theory]
    [InlineData("Score++;")]
    [InlineData("++Score;")]
    [InlineData("Score--;")]
    public void IncrementIsReadAndWrite(string statement)
    {
        var a = Analyze(Score, $"void L() {{ {statement} }}");
        a.AssertClean();
        a.AssertEdges("L", reads: ["Score"], writes: ["Score"]);
    }

    [Fact]
    public void StructMemberAssignmentWritesWholeVariable()
    {
        var a = Analyze("Vector2 ShipPos = Vector2.Zero;", "void L() { ShipPos.X = 3; }");
        a.AssertClean();
        a.AssertEdges("L", writes: ["ShipPos"]);
        Assert.True(a.HasEdge("L", "ShipPos", EdgeKinds.Write));
    }

    [Fact]
    public void RefArgumentIsReadAndWrite_OutArgumentIsWrite()
    {
        var a = Analyze(Score, Lives,
            "void Bump(ref int x) { x++; }",
            "bool Produce(out int x) { x = 1; return true; }",
            "void L() { Bump(ref Score); Produce(out Lives); }");
        a.AssertClean();
        a.AssertEdges("L", reads: ["Score"], writes: ["Lives", "Score"]);
        Assert.Equal(NodeKinds.Helper, a.Graph.Node("Bump")!.Kind);
        Assert.True(a.HasEdge("L", "Bump", EdgeKinds.Call));
    }

    [Fact]
    public void ComponentIndexReadAndWrite()
    {
        var a = Analyze(Position, Velocity, "Entity Target = default;",
            "void L() { Position[Target] = Velocity[Target]; }");
        a.AssertClean();
        a.AssertEdges("L", reads: ["Target", "Velocity"], writes: ["Position"]);
    }

    [Fact]
    public void ComponentIndexCompoundAssignmentIsReadAndWrite()
    {
        var a = Analyze(Position, "Entity Target = default;", "void L() { Position[Target] += Vector2.One; }");
        a.AssertClean();
        a.AssertEdges("L", reads: ["Position", "Target"], writes: ["Position"]);
    }

    [Fact]
    public void ComponentHasTryGetAreReads_RemoveIsWrite()
    {
        var a = Analyze(Position, Velocity,
            "void L() { foreach (var (e, v) in Velocity) { if (Position.Has(e) && Position.TryGet(e, out var p) && p.X > 9) Velocity.Remove(e); } }");
        a.AssertClean();
        a.AssertEdges("L", reads: ["Position", "Velocity"], writes: ["Velocity"]);
    }

    [Fact]
    public void ForeachOverComponentIsRead()
    {
        var a = Analyze(Position, Score, "void L() { var n = 0; foreach (var (e, p) in Position) n++; Score = n; }");
        a.AssertClean();
        a.AssertEdges("L", reads: ["Position"], writes: ["Score"]);
    }

    [Fact]
    public void LinqOverComponentIsRead()
    {
        var a = Analyze(Position, Score, "void L() { Score = Position.Count(p => p.Value.X > 0) + Position.Count; }");
        a.AssertClean();
        a.AssertEdges("L", reads: ["Position"], writes: ["Score"]);
    }

    [Fact]
    public void EventEmitIsWrite_EnumerationIsRead()
    {
        var a = Analyze(Score, "record Hit(int Points);", "Event<Hit> Hits;",
            "void Emitter() { Hits.Emit(new Hit(5)); }",
            "void Receiver() { foreach (var h in Hits) Score += h.Points; }");
        a.AssertClean();
        a.AssertEdges("Emitter", reads: [], writes: ["Hits"]);
        a.AssertEdges("Receiver", reads: ["Hits", "Score"], writes: ["Score"]);
        Assert.Equal(["Emitter", "Receiver"], a.Graph.Order);
    }

    [Fact]
    public void LambdaAndLocalFunctionAccessesCountForEnclosingListener()
    {
        var a = Analyze(Score, Lives,
            "void L() { Func<int> get = () => Lives; Action set = () => Score = get(); set(); int Twice() => Lives * 2; _ = Twice(); }");
        a.AssertClean();
        a.AssertEdges("L", reads: ["Lives"], writes: ["Score"]);
    }

    [Fact]
    public void PreviousCallsAreRecordedAsPreviousReads()
    {
        var a = Analyze(Score, Lives, Position, "Entity Target = default;",
            "void L() { Lives = Previous(Score) + (int)Previous(Position)[Target].X; }");
        a.AssertClean();
        a.AssertEdges("L", reads: ["Target"], writes: ["Lives"], previous: ["Position", "Score"]);
        Assert.True(a.HasEdge("Score", "L", EdgeKinds.PreviousRead));
        Assert.False(a.HasEdge("Score", "L", EdgeKinds.Read));
    }

    [Fact]
    public void PreviousParameterOnPerEntityListener()
    {
        var a = Analyze(Position, Velocity,
            "void Bounce([Previous] in Vector2 Position, ref Vector2 Velocity) { if (Position.X < 0) Velocity = -Velocity; }");
        a.AssertClean();
        a.AssertEdges("Bounce", reads: ["Velocity"], writes: ["Velocity"], previous: ["Position"]);
    }

    [Fact]
    public void PreviousOnNonVariableIsError()
    {
        var a = Analyze(Score, "void L() { Score = Previous(3); }");
        a.AssertDiagnostic(Codes.InvalidPrevious, "L");
    }

    [Fact]
    public void WritingThroughPreviousIsError()
    {
        var a = Analyze(Position, "void L() { foreach (var (e, p) in Position) Previous(Position)[e] = p; }");
        a.AssertDiagnostic(Codes.InvalidPrevious, "L");
    }

    [Fact]
    public void BuiltinsAreReadsAndSpawnDestroyWriteEntities()
    {
        var a = Analyze(Position,
            "void Spawner() { if (Keys.Pressed(Key.Space)) { var e = Spawn(); Position[e] = new Vector2(Time, DeltaTime); } }",
            "void Killer(Entity e, in Vector2 Position) { if (Position.X > ScreenWidth) Destroy(e); }");
        a.AssertClean();
        a.AssertEdges("Spawner", reads: ["DeltaTime", "Keys", "Time"], writes: ["Entities", "Position"]);
        a.AssertEdges("Killer", reads: ["Position", "ScreenWidth"], writes: ["Entities"]);
        Assert.Equal(NodeKinds.Builtin, a.Graph.Node("Keys")!.Kind);
        Assert.Equal(NodeKinds.Builtin, a.Graph.Node("Entities")!.Kind);
    }

    // ------------------------------------------------------------------ declaration classification

    [Fact]
    public void DeclarationKindsAreDerivedFromShape()
    {
        var a = Analyze(Score, Position, Velocity, "record Hit(int Points);", "Event<Hit> Hits;", "enum Size { Small, Large }",
            "const float Thrust = 200f;",
            "void Integrate(ref Vector2 Position, in Vector2 Velocity) { Position += Velocity * DeltaTime; }",
            "void Reset() { Score = 0; }",
            "float Twice(float x) => x * 2;",
            "void Hud() { DrawText(Score.ToString(), 1, 1, 10, Color.White); }");
        a.AssertClean();
        Assert.Equal(NodeKinds.Global, a.Graph.Node("Score")!.Kind);
        Assert.Equal(NodeKinds.Component, a.Graph.Node("Position")!.Kind);
        Assert.Equal("Vector2", a.Graph.Node("Position")!.Type);
        Assert.Equal(NodeKinds.Event, a.Graph.Node("Hits")!.Kind);
        Assert.Equal(NodeKinds.PerEntityListener, a.Graph.Node("Integrate")!.Kind);
        Assert.Equal(NodeKinds.GlobalListener, a.Graph.Node("Reset")!.Kind);
        Assert.Equal(NodeKinds.Helper, a.Graph.Node("Twice")!.Kind);
        Assert.Equal(NodeKinds.Sink, a.Graph.Node("Hud")!.Kind);
        Assert.Null(a.Graph.Node("Hit"));
        Assert.Null(a.Graph.Node("Thrust"));
        Assert.Contains(a.Graph.Fragments, f => f is { Name: "Hit", Kind: "record" });
    }

    [Fact]
    public void PerEntityListenerParameterTypeMismatchIsError()
    {
        var a = Analyze(Position, "void L(ref float Position) { Position = 1; }");
        a.AssertDiagnostic(Codes.InvalidPerEntityListener, "L");
    }

    [Fact]
    public void PerEntityListenerWithUnknownParameterIsError()
    {
        var a = Analyze(Position, "void L(ref Vector2 Position, in float Mass) { }");
        a.AssertDiagnostic(Codes.InvalidPerEntityListener, "L");
    }

    [Fact]
    public void PreviousParameterMustBeIn()
    {
        var a = Analyze(Position, "void L([Previous] ref Vector2 Position) { }");
        a.AssertDiagnostic(Codes.InvalidPrevious, "L");
    }

    // ------------------------------------------------------------------ rules

    [Fact]
    public void HelperReadingVariableIsImpure()
    {
        var a = Analyze(Score, "int Bonus(int x) => x + Score;");
        var d = a.AssertDiagnostic(Codes.ImpureHelper, "Bonus");
        Assert.Contains("Score", d.Message);
        Assert.Equal(1, d.Line);
    }

    [Theory]
    [InlineData("int Bonus(int x) => x + (int)Time;")]
    [InlineData("Entity Make(int x) => Spawn();")]
    [InlineData("int Bonus(int x) => Previous(Score);")]
    public void HelperUsingBuiltinStateIsImpure(string helper)
    {
        var a = Analyze(Score, helper);
        a.AssertDiagnostic(Codes.ImpureHelper);
    }

    [Fact]
    public void HelperMayUseChaos()
    {
        var a = Analyze("float Jitter(float x) => x + ChaosRange(-1, 1, x, 7);");
        a.AssertClean();
    }

    [Theory]
    [InlineData("System.Collections.Generic.List<int> Items = new();")]
    [InlineData("int[] Items = new int[3];")]
    [InlineData("Component<System.Collections.Generic.List<int>> Items;")]
    [InlineData("Event<int[]> Items;")]
    [InlineData("ImmutableList<System.Collections.Generic.List<int>> Items = ImmutableList<System.Collections.Generic.List<int>>.Empty;")]
    public void MutableStateTypesAreErrors(string declaration)
    {
        var a = Analyze(declaration);
        a.AssertDiagnostic(Codes.MutableType, "Items");
    }

    [Fact]
    public void RecordWithSetterIsMutable()
    {
        var a = Analyze("record Box { public int V { get; set; } }", "Box Thing = new Box();");
        a.AssertDiagnostic(Codes.MutableType, "Thing");
    }

    [Theory]
    [InlineData("ImmutableList<int> Items = ImmutableList<int>.Empty;")]
    [InlineData("ImmutableArray<Vector2> Items = ImmutableArray<Vector2>.Empty;")]
    [InlineData("string Items = \"\";")]
    [InlineData("(int A, float B) Items = (1, 2f);")]
    [InlineData("Entity? Items = null;")]
    public void ImmutableStateTypesAreAllowed(string declaration)
    {
        Analyze(declaration).AssertClean();
    }

    [Fact]
    public void RecordWithMethodIsError()
    {
        var a = Analyze("record Hit(int Points) { public int Double() => Points * 2; }");
        a.AssertDiagnostic(Codes.RecordMember, "Hit");
    }

    [Theory]
    [InlineData("class Thing { }", "Thing")]
    [InlineData("interface IThing { }", "IThing")]
    [InlineData("static int Score = 0;", "Score")]
    [InlineData("async void L() { }", "L")]
    [InlineData("void L() { unsafe { } }", "L")]
    [InlineData("int Prop { get; set; }", "Prop")]
    [InlineData("readonly int X = 3;", "X")]
    public void DisallowedConstructs(string fragment, string name)
    {
        var a = Analyze(fragment);
        a.AssertDiagnostic(Codes.DisallowedConstruct, name);
    }

    [Fact]
    public void AwaitIsDisallowed()
    {
        var a = Analyze("void L() { Func<System.Threading.Tasks.Task> f = async () => await System.Threading.Tasks.Task.Delay(1); }");
        a.AssertDiagnostic(Codes.DisallowedConstruct, "L");
    }

    [Fact]
    public void UsingAndNamespaceAreDisallowed()
    {
        var a = Analyze("using System.IO;\nint Score = 0;");
        a.AssertDiagnostic(Codes.DisallowedConstruct);
        var b = Analyzer.Analyze(ProgramSource.FromFragments(("Score", "namespace Foo { }")));
        Assert.True(b.HasErrors);
    }

    [Theory]
    [InlineData("float R() => (float)new Random(1).NextDouble();")]
    [InlineData("string R() => System.IO.File.ReadAllText(\"x\");")]
    [InlineData("int R() => System.Threading.Thread.CurrentThread.ManagedThreadId;")]
    [InlineData("string R() => typeof(int).GetMethods().Length.ToString();")]
    [InlineData("int R() { Console.WriteLine(); return 0; }")]
    [InlineData("int R() => 1.GetType().Name.Length;")]
    [InlineData("int R() => \"x\".GetHashCode();")]
    [InlineData("int R() => System.HashCode.Combine(1, 2);")]
    [InlineData("Guid R() => Guid.NewGuid();")]
    [InlineData("long R() => System.Diagnostics.Stopwatch.GetTimestamp();")]
    [InlineData("int R() => Environment.TickCount;")]
    public void DisallowedApis(string fragment)
    {
        var a = Analyze(fragment);
        a.AssertDiagnostic(Codes.DisallowedApi, "R");
    }

    [Fact]
    public void ComponentTablesCannotBeAliased()
    {
        var a = Analyze(Position, "void L() { var p = Position; }");
        a.AssertDiagnostic(Codes.ComponentAliasing, "L");
    }

    [Fact]
    public void ComponentTablesCannotBePassedToHelpers()
    {
        var a = Analyze(Position, "int Count(Component<Vector2> c) => 0;", "int N = 0;", "void L() { N = Count(Position); }");
        a.AssertDiagnostic(Codes.ComponentAliasing, "L");
    }

    [Fact]
    public void ListenersCannotBeCalled()
    {
        var a = Analyze(Score, "void A() { Score = 1; }", "void B() { A(); }");
        a.AssertDiagnostic(Codes.ListenerCalled, "B");
    }

    [Fact]
    public void GlobalInitializerCannotReadVariables()
    {
        var a = Analyze(Score, "int Lives = Score + 1;");
        a.AssertDiagnostic(Codes.InvalidInitializer, "Lives");
    }

    [Fact]
    public void GlobalInitializerMayCallPureHelpers()
    {
        var a = Analyze("int Lives = Start(3);", "int Start(int x) => x * 2;");
        a.AssertClean();
    }

    [Fact]
    public void GlobalWithoutInitializerIsError()
    {
        var a = Analyze("int Score;");
        a.AssertDiagnostic(Codes.InvalidVariable, "Score");
    }

    [Fact]
    public void ReservedNamesAreErrors()
    {
        Analyze("float Time = 0;").AssertDiagnostic(Codes.ReservedName, "Time");
        Analyze("void Spawn() { }").AssertDiagnostic(Codes.ReservedName, "Spawn");
    }

    // ------------------------------------------------------------------ storage rules

    [Fact]
    public void FileNameMustMatchDeclaration()
    {
        var a = Analyzer.Analyze(ProgramSource.FromFragments(("Points", "int Score = 0;")));
        a.AssertDiagnostic(Codes.FileNameMismatch, "Points");
    }

    [Fact]
    public void OneDeclarationPerFile()
    {
        var a = Analyzer.Analyze(ProgramSource.FromFragments(("Score", "int Score = 0;\nint Lives = 3;")));
        a.AssertDiagnostic(Codes.OneDeclarationPerFile, "Score");
    }

    [Fact]
    public void SubdirectoriesAreErrors()
    {
        var dir = Directory.CreateTempSubdirectory("ripple-test-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "Score.cs"), "int Score = 0;");
            Directory.CreateDirectory(Path.Combine(dir, "nested"));
            var a = Analyzer.Analyze(ProgramSource.FromDirectory(dir));
            a.AssertDiagnostic(Codes.SubdirectoryNotAllowed);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void CompileErrorsAreReportedWithFragmentAndLine()
    {
        var a = Analyze(Score, "void L()\n{\n    Score = Nope;\n}");
        var d = a.AssertDiagnostic(Codes.CompileError, "L");
        Assert.Equal(3, d.Line);
        Assert.Contains("Nope", d.Message);
    }

    // ------------------------------------------------------------------ ordering, cycles, warnings

    [Fact]
    public void OrderIsTopologicalWithNameTieBreak()
    {
        var a = Analyze("int A = 0;", "int B = 0;", "int C = 0;", "int D = 0;",
            "void Zeta() { A = 1; }",          // writes A
            "void Alpha() { B = A; }",         // reads A, writes B
            "void Mid() { C = B + A; }",       // reads A, B
            "void Beta() { D += 1; }");        // independent of the chain
        a.AssertNoErrors();
        var order = a.Graph.Order.ToList();
        Assert.True(order.IndexOf("Zeta") < order.IndexOf("Alpha"));
        Assert.True(order.IndexOf("Alpha") < order.IndexOf("Mid"));
        Assert.Equal(["Beta", "Zeta", "Alpha", "Mid"], order);
    }

    [Fact]
    public void SelfEdgesAreIgnoredForOrdering()
    {
        var a = Analyze(Score, "void L() { Score += 100; }");
        a.AssertClean();
        Assert.Equal(["L"], a.Graph.Order);
    }

    [Fact]
    public void IllegalCycleIsDetectedAndExplained()
    {
        var a = Analyze(Position, Velocity,
            "void Integrate(ref Vector2 Position, in Vector2 Velocity) { Position += Velocity; }",
            "void Bounce() { foreach (var (e, p) in Position) if (p.X < 0) Velocity[e] = Vector2.One; }");
        var d = a.AssertDiagnostic(Codes.Cycle);
        Assert.Contains("Bounce", d.Message);
        Assert.Contains("Integrate", d.Message);
        Assert.Contains("Previous(", d.Message);
    }

    [Fact]
    public void PreviousBreaksCycle()
    {
        var a = Analyze(Position, Velocity,
            "void Integrate(ref Vector2 Position, in Vector2 Velocity) { Position += Velocity; }",
            "void Bounce() { foreach (var (e, p) in Previous(Position)) if (p.X < 0) Velocity[e] = Vector2.One; }");
        a.AssertNoErrors();
        Assert.True(a.HasEdge("Position", "Bounce", EdgeKinds.PreviousRead));
        Assert.Equal(["Bounce", "Integrate"], a.Graph.Order);
    }

    [Fact]
    public void ThreeListenerCycleIsDetected()
    {
        var a = Analyze("int A = 0;", "int B = 0;", "int C = 0;",
            "void P() { B = A; }", "void Q() { C = B; }", "void R() { A = C; }");
        var d = a.AssertDiagnostic(Codes.Cycle);
        Assert.Contains("P writes B, which Q reads", d.Message);
    }

    [Fact]
    public void MultiWriterIsWarning()
    {
        var a = Analyze(Score, "bool Reset = false;",
            "void ScoreOnTick() { Score += 1; }",
            "void Restart() { if (Reset) Score = 0; }");
        a.AssertNoErrors();
        var d = a.AssertDiagnostic(Codes.MultiWriter, "Score");
        Assert.Equal(Severity.Warning, d.Severity);
        Assert.True(a.Graph.Node("Score")!.MultiWriter);
        // The pure writer runs before the read-modify-write writer.
        Assert.Equal(["Restart", "ScoreOnTick"], a.Graph.Order);
    }

    [Fact]
    public void TwoReadModifyWriteWritersDoNotFormACycle()
    {
        var a = Analyze(Position, Velocity,
            "void Integrate(ref Vector2 Position, in Vector2 Velocity) { Position += Velocity; }",
            "void Wrap(ref Vector2 Position) { Position = Vector2.Clamp(Position, Vector2.Zero, Vector2.One); }");
        a.AssertNoErrors();
        a.AssertDiagnostic(Codes.MultiWriter, "Position");
        Assert.Equal(["Integrate", "Wrap"], a.Graph.Order);
    }

    // A splitter reacting to hits spawns pieces; the hit detector reads Position. The pieces are invisible
    // to queries until next frame, so initializing them must not order Split before Hits.
    private const string HitDetector = "void Hits() { foreach (var (e, p) in Position) if (p.X > 10) Pops.Emit(e); }";
    private const string Pops = "Event<Entity> Pops;";

    [Fact]
    public void SpawnInitializationDoesNotCreateOrderingEdges()
    {
        var a = Analyze(Position, Pops, HitDetector,
            "void Split() { foreach (var hit in Pops) { var piece = Spawn(); Position[piece] = Vector2.Zero; } }");
        a.AssertNoErrors();
        Assert.Equal(["Hits", "Split"], a.Graph.Order);
        Assert.Contains(a.Graph.Edges, e => e is { From: "Split", To: "Position", Kind: EdgeKinds.Write, SpawnInit: true });
    }

    [Fact]
    public void SpawnInitWithReadsOfTheNewEntityStaysPrivate()
    {
        var a = Analyze(Position, Pops, HitDetector,
            "void Split() { foreach (var hit in Pops) { var piece = Spawn(); Position[piece] = Vector2.One; if (Position.Has(piece) && Position[piece].X > 0) Destroy(piece); } }");
        a.AssertNoErrors();
        Assert.Contains("Position", a.Listeners["Split"].SpawnInitWrites);
    }

    [Theory]
    [InlineData("Pops.Emit(piece);")]                 // the id is published in an event
    [InlineData("Last = piece;")]                     // stored in a global
    [InlineData("Position[hit] = Position[piece];")]  // a real write to another entity in the same listener
    [InlineData("piece = hit;")]                      // the local is reassigned
    public void SpawnInitKeepsOrderingWhenTheEntityEscapes(string escape)
    {
        var a = Analyze(Position, Pops, HitDetector, "Entity Last = default;",
            $"void Split() {{ foreach (var hit in Pops) {{ var piece = Spawn(); Position[piece] = Vector2.Zero; {escape} }} }}");
        a.AssertDiagnostic(Codes.Cycle);
        Assert.DoesNotContain("Position", a.Listeners["Split"].SpawnInitWrites);
    }

    [Fact]
    public void SinkDetection()
    {
        var a = Analyze(Score, Position,
            "void Hud() { DrawText(Score.ToString(), 1, 1, 10, Color.White); }",
            "void DrawDots(in Vector2 Position) { DrawCircle(Position, 2, Color.Red); }",
            "void Tick() { Score++; }");
        a.AssertClean();
        Assert.Equal(NodeKinds.Sink, a.Graph.Node("Hud")!.Kind);
        Assert.Equal(NodeKinds.Sink, a.Graph.Node("DrawDots")!.Kind);
        Assert.True(a.Graph.Node("DrawDots")!.PerEntity);
        Assert.Equal(["Tick", "DrawDots", "Hud"], a.Graph.Order);
    }

    [Fact]
    public void DrawingOutsideSinkIsError()
    {
        var a = Analyze(Score, "void Hud() { Score++; DrawText(Score.ToString(), 1, 1, 10, Color.White); }");
        var d = a.AssertDiagnostic(Codes.DrawingOutsideSink, "Hud");
        Assert.Contains("writes Score", d.Message);
    }

    [Fact]
    public void DrawingInHelperIsError()
    {
        var a = Analyze("int Dot(int x) { DrawCircle(Vector2.Zero, x, Color.Red); return x; }");
        a.AssertDiagnostic(Codes.DrawingOutsideSink, "Dot");
    }

    [Fact]
    public void GraphJsonMatchesSchema()
    {
        var a = Analyze(Score, Position, Velocity,
            "void Integrate(ref Vector2 Position, in Vector2 Velocity) { Position += Velocity * DeltaTime; }",
            "void L() { Score += 1; }");
        using var doc = System.Text.Json.JsonDocument.Parse(a.Graph.ToJson());
        var root = doc.RootElement;
        Assert.Contains(root.GetProperty("nodes").EnumerateArray(), n =>
            n.GetProperty("id").GetString() == "Position" && n.GetProperty("kind").GetString() == "component" && n.GetProperty("type").GetString() == "Vector2");
        Assert.Contains(root.GetProperty("nodes").EnumerateArray(), n =>
            n.GetProperty("id").GetString() == "DeltaTime" && n.GetProperty("kind").GetString() == "builtin");
        Assert.Contains(root.GetProperty("edges").EnumerateArray(), e =>
            e.GetProperty("from").GetString() == "Integrate" && e.GetProperty("to").GetString() == "Position" && e.GetProperty("kind").GetString() == "write");
        Assert.Contains(root.GetProperty("edges").EnumerateArray(), e =>
            e.GetProperty("from").GetString() == "Velocity" && e.GetProperty("to").GetString() == "Integrate" && e.GetProperty("kind").GetString() == "read");
        Assert.Equal(2, root.GetProperty("order").GetArrayLength());
        Assert.Equal(System.Text.Json.JsonValueKind.Array, root.GetProperty("diagnostics").ValueKind);
    }
}
