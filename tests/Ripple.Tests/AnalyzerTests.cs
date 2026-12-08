using System.Text.Json;
using Ripple.Core;
using static Ripple.Tests.Fixture;

namespace Ripple.Tests;

/// <summary>M1: one small fixture program per language rule (REACTIONS_SPEC 2–6, 8).</summary>
public class AnalyzerTests
{
    private const string Score = "int Score = 0;";
    private const string Lives = "int Lives = 3;";
    private const string Position = "Component<Vector2> Position;";
    private const string Velocity = "Component<Vector2> Velocity;";

    /// <summary>The usual per-frame trigger, and the reaction id it gives.</summary>
    private const string Tick = "Written<float> DeltaTime";
    private const string EachFrame = "on Written DeltaTime";

    // ------------------------------------------------------------------ reads and writes

    [Fact]
    public void ReadsWritesAndTheTrigger()
    {
        ProgramAnalysis a = Analyze(Score, Lives, $"void On({Tick}) {{ Lives = Score; }}");
        a.AssertClean();
        a.AssertEdges(EachFrame, reads: ["Score"], writes: ["Lives"]);
        Assert.True(a.HasEdge("Score", EachFrame, EdgeKinds.Read));
        Assert.True(a.HasEdge(EachFrame, "Lives", EdgeKinds.Write));
        Assert.True(a.HasEdge("DeltaTime", EachFrame, EdgeKinds.Trigger));
        Assert.Equal("each frame", a.Graph.Node(EachFrame)!.Label);
    }

    [Theory]
    [InlineData("Score += 100;")]
    [InlineData("Score -= 100;")]
    [InlineData("Score++;")]
    [InlineData("--Score;")]
    [InlineData("Score += 1; Score -= 2;")]
    public void AddingOperatorsAdd(string statement)
    {
        ProgramAnalysis a = Analyze(Score, $"void On({Tick}) {{ {statement} }}");
        a.AssertClean();
        Assert.Equal(WriteKind.Add, a.Listeners[EachFrame].KindOfWrite("Score"));
        Assert.Equal("add", a.Graph.Edges.Single(e => e.Kind == EdgeKinds.Write).Mark);
    }

    [Theory]
    [InlineData("Score *= 2;")]
    [InlineData("Score += 1; Score = 0;")]
    [InlineData("Score = Score + 1;")]
    public void OtherWritesSet(string statement)
    {
        ProgramAnalysis a = Analyze(Score, $"void On({Tick}) {{ {statement} }}");
        a.AssertClean();
        Assert.Equal(WriteKind.Set, a.Listeners[EachFrame].KindOfWrite("Score"));
    }

    [Fact]
    public void AddsOnNonAdditiveTypesSet()
    {
        ProgramAnalysis a = Analyze("bool Flag = false;", "Component<string> Label;",
            $"void On({Tick}) {{ Flag |= true; }}",
            $"void On({Tick}, ref string Label) {{ Label += \"!\"; }}");
        a.AssertClean();
        Assert.Equal(WriteKind.Set, a.Listeners[EachFrame].KindOfWrite("Flag"));
        Assert.Equal(WriteKind.Set, a.Listeners[$"{EachFrame} per Label"].KindOfWrite("Label")); // a ref parameter adds the difference: strings cannot
    }

    [Fact]
    public void InputsAreWorldVariables()
    {
        ProgramAnalysis a = Analyze(Position,
            "void On(bool KeySpace) { if (!KeySpace) return; Entity e = Spawn(); Position[e] = new Vector2(Time, ScreenWidth); }");
        a.AssertClean();
        a.AssertEdges("on KeySpace", reads: ["ScreenWidth", "Time"], writes: ["Position"]);
        Assert.Equal("input", a.Graph.Node("KeySpace")!.World);
        Assert.True(a.HasEdge("on KeySpace", "Position", EdgeKinds.SpawnInit));
    }

    // ------------------------------------------------------------------ definitions

    [Fact]
    public void GlobalDefinitionsAreVariablesWithDefinesEdges()
    {
        ProgramAnalysis a = Analyze(Lives, "bool GameOver => Lives <= 0;", "bool Done { get { return GameOver; } }", "void On(bool Done) { }");
        a.AssertClean();
        GraphNode node = a.Graph.Node("GameOver")!;
        Assert.Equal(NodeKinds.Variable, node.Kind);
        Assert.True(node.Defined);
        Assert.True(a.HasEdge("Lives", "GameOver", EdgeKinds.Defines));
        Assert.True(a.HasEdge("GameOver", "Done", EdgeKinds.Defines));
        Assert.True(a.HasEdge("Done", "on Done", EdgeKinds.Trigger));
        Assert.DoesNotContain(a.Graph.Nodes, n => n.Kind is not (NodeKinds.Variable or NodeKinds.Reaction));
        List<string> order = a.Graph.Order.ToList();
        Assert.True(order.IndexOf("GameOver") < order.IndexOf("Done"));
    }

    [Fact]
    public void PerEntityDefinitionsReadLikeComponents()
    {
        ProgramAnalysis a = Analyze(Velocity, "float Speed(in Vector2 Velocity) => Velocity.Length();", "bool Fast(in float Speed) => Speed > 10;",
            "float Top = 0;", $"void On({Tick}) {{ float t = 0f; foreach ((Entity e, float s) in Speed) if (Speed.Has(e)) t = MathF.Max(t, Speed[e]); Top = t; }}",
            $"void On({Tick}, in bool Fast) {{ }}");
        a.AssertClean();
        Assert.True(a.Graph.Node("Speed")!.PerEntity);
        Assert.True(a.HasEdge("Velocity", "Speed", EdgeKinds.Defines));
        Assert.True(a.HasEdge("Speed", "Fast", EdgeKinds.Defines));
        a.AssertEdges(EachFrame, reads: ["Speed"], writes: ["Top"]);
        Assert.True(a.Graph.Node($"{EachFrame} per Fast")!.PerEntity);
    }

    [Fact]
    public void AdditiveDefinitionsHavePartsKeyedByEntitySet()
    {
        ProgramAnalysis a = Analyze(Position, "DrawList Screen => Text(\"hi\", 1, 1, 10, Color.White);",
            "DrawList Screen(in Vector2 Position) => Circle(Position, 2, Color.Red);");
        a.AssertClean();
        DefinitionDecl screen = a.Definitions["Screen"];
        Assert.True(screen.Additive);
        Assert.Equal(["", "Position"], screen.Parts.Select(p => p.Key));
        Assert.Contains(a.Source.Fragments, f => f.Name == "Screen per Position");
        Assert.Equal("output", a.Graph.Node("Screen")!.World);
        Assert.True(a.HasEdge("Position", "Screen", EdgeKinds.Defines));
    }

    [Fact]
    public void TwoAdditivePartsWithTheSameKeyAreAnError()
    {
        ProgramAnalysis a = Analyze(Position, "DrawList Screen(in Vector2 Position) => Circle(Position, 2, Color.Red);",
            "DrawList Screen(in Vector2 Position) => Circle(Position, 3, Color.Blue);");
        a.AssertDiagnostic(Codes.DuplicatePart);
    }

    [Fact]
    public void WritingADefinedVariableIsAnError()
    {
        ProgramAnalysis a = Analyze(Lives, "bool GameOver => Lives <= 0;", $"void On({Tick}) {{ GameOver = true; }}",
            $"void On(bool KeyX) {{ Screen = DrawList.Empty; }}");
        a.AssertDiagnostic(Codes.DefinedVariableWritten, EachFrame);
        Assert.True(a.HasErrors);
    }

    [Theory]
    [InlineData("int Twice => Score++ * 2;")]
    [InlineData("int Twice { get { Score = 1; return 2; } }")]
    [InlineData("int Twice { get { Spawn(); return 2; } }")]
    public void DefinitionsWithSideEffectsAreErrors(string definition)
    {
        ProgramAnalysis a = Analyze(Score, definition);
        Assert.Contains(a.Diagnostics, d => d.Code is Codes.ImpureDefinition or Codes.DefinedVariableWritten or Codes.VariableByRef);
    }

    [Fact]
    public void ADefinitionLoopIsAnError()
    {
        ProgramAnalysis a = Analyze("int A => B + 1;", "int B => A + 1;");
        RippleDiagnostic d = a.AssertDiagnostic(Codes.DefinitionLoop);
        Assert.Contains("A", d.Message);
        Assert.DoesNotContain("Next", d.Message);
        Assert.Empty(Assert.Single(a.Graph.Loops).Links);
    }

    // ------------------------------------------------------------------ reactions and triggers

    [Fact]
    public void TriggerFormsAndKeys()
    {
        ProgramAnalysis a = Analyze(Score, "record Hit(int Points);", "Hit LastHit = new Hit(0);",
            "void On(int Score) { }", "void On(Written<Hit> LastHit) { }", "void On(Next<Changed<int>> Score) { }",
            "void On(Next<Written<Hit>> LastHit) { }");
        a.AssertClean();
        Assert.True(a.HasEdge("Score", "on Score", EdgeKinds.Trigger));
        Assert.Equal("change", a.Graph.Edges.Single(e => e.To == "on Score").Mark);
        Assert.True(a.HasEdge("LastHit", "on Written LastHit", EdgeKinds.Trigger));
        Assert.True(a.HasEdge("Score", "on Next Score", EdgeKinds.Next));
        Assert.True(a.HasEdge("LastHit", "on Next Written LastHit", EdgeKinds.Next));
        Assert.Equal("on every LastHit write", a.Graph.Node("on Written LastHit")!.Label);
        Assert.Equal("next frame, when Score changes", a.Graph.Node("on Next Score")!.Label);
    }

    [Fact]
    public void AReactionHasExactlyOneTrigger()
    {
        Analyze(Score, "void On() { Score = 1; }").AssertDiagnostic(Codes.NoTrigger);
        ProgramAnalysis two = Analyze(Score, Lives, "void On(int Score, int Lives) { }");
        Assert.Contains("define a variable that combines them", two.AssertDiagnostic(Codes.MixedTriggers).Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void TriggerTypeMismatchIsAnError()
    {
        Analyze(Score, "void On(float Score) { }").AssertDiagnostic(Codes.InvalidTrigger);
        Analyze("bool GameOver => true;", "void On(Written<bool> GameOver) { }").AssertDiagnostic(Codes.WrittenDefinition);
    }

    [Fact]
    public void TwoReactionsWithTheSameKeyAreAnError()
    {
        ProgramAnalysis a = Analyze(Score, Lives, $"void On({Tick}) {{ Score += 1; }}", $"void On({Tick}) {{ Lives = 3; }}");
        Assert.Equal(2, a.Diagnostics.Count(d => d.Code == Codes.DuplicateKey));
        // A different iteration set or an Entity parameter is a different key.
        Analyze(Position, Velocity, $"void On({Tick}, ref Vector2 Position) {{ }}", $"void On({Tick}, in Vector2 Velocity) {{ }}",
            $"void On({Tick}, Entity e, in Vector2 Velocity) {{ }}").AssertClean();
        // T and Changed<T> run under the same circumstances: one key.
        Analyze(Score, "void On(int Score) { }", "void On(Changed<int> Score) { }").AssertDiagnostic(Codes.DuplicateKey);
    }

    [Fact]
    public void ReactionsAreNamedByWhatTheyDo()
    {
        // The name is what the graph shows; the key still decides that there is one block per trigger and entity set.
        ProgramAnalysis a = Analyze(Score, $"void Bump({Tick}) {{ Score += 1; }}");
        a.AssertClean();
        GraphNode node = a.Graph.Node("Bump")!;
        Assert.Equal(NodeKinds.Reaction, node.Kind);
        Assert.Equal("each frame", node.Label);
        Assert.Equal(EachFrame, node.Key);
        Assert.Equal("Bump", a.ExpectedFragmentNames["Bump"]);
        Assert.True(a.HasEdge("Bump", "Score", EdgeKinds.Write));

        // Two names, one key: still one block per key.
        Analyze(Score, $"void Bump({Tick}) {{ Score += 1; }}", $"void Count({Tick}) {{ Score += 2; }}").AssertDiagnostic(Codes.DuplicateKey);
        // A name says what it does, so a reaction is never called like a helper.
        Analyze(Score, $"void Bump({Tick}) {{ Score += 1; }}", "void Twice(bool KeyX) { Bump(default); }").AssertDiagnostic(Codes.ListenerCalled);
    }

    [Fact]
    public void PerEntityTriggersNeedAnEntity()
    {
        ProgramAnalysis a = Analyze("Component<int> Hp;", "int Deaths = 0;", "void On(Entity e, Written<int> Hp) { Deaths += 1; }");
        a.AssertClean();
        Assert.True(a.Graph.Node("on Written Hp with Entity")!.PerEntity);
        Analyze("Component<int> Hp;", "void On(Written<int> Hp) { }").AssertDiagnostic(Codes.InvalidFunction);
    }

    [Fact]
    public void FileNamesFollowNamesOrKeys()
    {
        // An unnamed reaction ('void On') goes by its key.
        ProgramAnalysis a = Analyzer.Analyze(ProgramSource.FromFragments(("Score", Score), ("Bump", $"void On({Tick}) {{ Score += 1; }}")));
        RippleDiagnostic d = a.AssertDiagnostic(Codes.FileNameMismatch, "Bump");
        Assert.Contains("'on Written DeltaTime.cs'", d.Message);
        Assert.Equal("on Written DeltaTime", a.ExpectedFragmentNames["Bump"]);

        // A named one by its name.
        ProgramAnalysis named = Analyzer.Analyze(ProgramSource.FromFragments(("Score", Score), ("Tally", $"void Bump({Tick}) {{ Score += 1; }}")));
        Assert.Contains("'Bump.cs'", named.AssertDiagnostic(Codes.FileNameMismatch, "Tally").Message);
    }

    // ------------------------------------------------------------------ schedule and loops

    [Fact]
    public void CauseEdgesOrderReactionsAndDefinitions()
    {
        ProgramAnalysis a = Analyze("int A = 0;", "int B = 0;", "int Twice => A * 2;", "int C = 0;",
            $"void On({Tick}) {{ A = 1; }}",
            "void On(int Twice) { B = Twice; }",
            "void On(bool KeyX) { C = A + B; }");  // reads A and B: reads order nothing
        a.AssertClean();
        List<string> order = a.Graph.Order.ToList();
        Assert.True(order.IndexOf(EachFrame) < order.IndexOf("Twice"));
        Assert.True(order.IndexOf("Twice") < order.IndexOf("on Twice"));
        Assert.Equal(0, order.IndexOf("on KeyX"));
    }

    [Fact]
    public void ATriggerLoopThroughADefinitionIsAnErrorWithAFixPerLink()
    {
        ProgramAnalysis a = Analyze("int X = 0;", "int Y = 0;", "int Double => X * 2;",
            "void On(int Double) { Y += 1; }", "void On(int Y) { X += 1; }");
        RippleDiagnostic d = a.AssertDiagnostic(Codes.TriggerLoop);
        Assert.Contains("Next", d.Message);
        GraphLoop loop = Assert.Single(a.Graph.Loops);
        Assert.Equal(["on Double", "on Y"], loop.Links.Select(l => l.Reaction).Order());
        Assert.Contains("Double", loop.Path);
    }

    [Fact]
    public void ALoopWithAnExplicitNextIsAccepted()
    {
        ProgramAnalysis a = Analyze("int X = 0;", "int Y = 0;", "void On(int X) { Y += 1; }", "void On(Next<int> Y) { if (Y.Value < 5) X += 1; }");
        a.AssertClean();
        Assert.Empty(a.Graph.Loops);
        Assert.True(a.HasEdge("Y", "on Next Y", EdgeKinds.Next));
    }

    [Fact]
    public void ManySettersOfAHappeningsOnlyVariableAreAllowed_ButSettersOfAReadVariableWarn()
    {
        Analyze("int Ping = 0;", "int Count = 0;", $"void On({Tick}) {{ Ping = 1; }}", "void On(bool KeyB) { Ping = 2; }",
            "void On(Written<int> Ping) { Count += 1; }").AssertClean();
        ProgramAnalysis a = Analyze(Score, "void On(bool KeyA) { Score = 1; }", "void On(bool KeyB) { Score = 2; }", "void On(int Score) { }");
        Assert.Equal(Severity.Warning, a.AssertDiagnostic(Codes.SetConflict).Severity);
        Assert.True(a.Graph.Node("Score")!.Conflict);
    }

    // ------------------------------------------------------------------ groups and graph JSON

    [Fact]
    public void TagComponentsDeriveGroups()
    {
        ProgramAnalysis a = Analyze(Position, Velocity, "Component<bool> BlackHole;",
            "ImmutableList<Vector2> Holes => BlackHole.Select(h => Position[h.Entity]).ToImmutableList();",
            "void On(int Wave) { Entity h = Spawn(); Position[h] = Vector2.Zero; BlackHole[h] = true; }", "int Wave = 0;",
            $"void On({Tick}, ref Vector2 Velocity, in Vector2 Position) {{ foreach (Vector2 h in Holes) Velocity += h - Position; }}",
            "DrawList Screen(in Vector2 Position, in bool BlackHole) => Circle(Position, 9, Color.Black);");
        a.AssertClean();
        GraphGroup group = Assert.Single(a.Graph.Groups, g => g.Component == "BlackHole");
        Assert.Contains("on Wave", group.Members);                                 // spawns entities with it
        Assert.Contains("Holes", group.Members);                                   // a definition reading it
        Assert.Contains($"{EachFrame} per Position Velocity", group.Members);       // reads Holes: it pulls toward black holes
    }

    [Fact]
    public void GraphJsonHasOnlyTheNewKinds()
    {
        ProgramAnalysis a = Analyze(Score, Position, Velocity, "bool High => Score > 10;",
            $"void On({Tick}, ref Vector2 Position, in Vector2 Velocity) {{ Position += Velocity * DeltaTime.Value; }}",
            "void On(Changed<bool> High) { }", $"void On({Tick}) {{ Score += 1; }}");
        using JsonDocument doc = System.Text.Json.JsonDocument.Parse(a.Graph.ToJson());
        JsonElement root = doc.RootElement;
        Assert.All(root.GetProperty("nodes").EnumerateArray(), n => Assert.Contains(n.GetProperty("kind").GetString(), new[] { "variable", "reaction" }));
        Assert.All(root.GetProperty("edges").EnumerateArray(), e => Assert.Contains(e.GetProperty("kind").GetString(), new[] { "trigger", "next", "defines", "read", "write", "spawnInit" }));
        Assert.Contains(root.GetProperty("nodes").EnumerateArray(), n => n.GetProperty("id").GetString() == "High" && n.GetProperty("defined").GetBoolean());
        Assert.Contains(root.GetProperty("nodes").EnumerateArray(), n => n.GetProperty("kind").GetString() == "reaction" && n.GetProperty("label").GetString() == "each frame, per Position, Velocity");
        Assert.Equal(JsonValueKind(root, "groups"), System.Text.Json.JsonValueKind.Array);
    }

    private static System.Text.Json.JsonValueKind JsonValueKind(System.Text.Json.JsonElement root, string name) => root.GetProperty(name).ValueKind;

    // ------------------------------------------------------------------ rules

    [Fact]
    public void HelperReadingVariableIsImpure()
    {
        ProgramAnalysis a = Analyze(Score, "int Bonus(int x) => x + Score;");
        RippleDiagnostic d = a.AssertDiagnostic(Codes.ImpureHelper, "Bonus");
        Assert.Contains("Score", d.Message);
        Assert.Equal(1, d.Line);
    }

    [Theory]
    [InlineData("int Bonus(int x) => x + (int)Time;")]
    [InlineData("Entity Make(int x) => Spawn();")]
    [InlineData("int Bonus(int x) => Previous(Score);")]
    public void HelperUsingBuiltinStateIsImpure(string helper)
    {
        ProgramAnalysis a = Analyze(Score, helper);
        a.AssertDiagnostic(Codes.ImpureHelper);
    }

    [Fact]
    public void HelperMayUseChaos()
    {
        ProgramAnalysis a = Analyze("float Jitter(float x) => x + ChaosRange(-1, 1, x, 7);");
        a.AssertClean();
    }

    [Theory]
    [InlineData("System.Collections.Generic.List<int> Items = new();")]
    [InlineData("int[] Items = new int[3];")]
    [InlineData("Component<System.Collections.Generic.List<int>> Items;")]
    [InlineData("ImmutableList<System.Collections.Generic.List<int>> Items = ImmutableList<System.Collections.Generic.List<int>>.Empty;")]
    public void MutableStateTypesAreErrors(string declaration)
    {
        ProgramAnalysis a = Analyze(declaration);
        a.AssertDiagnostic(Codes.MutableType, "Items");
    }

    [Fact]
    public void RecordWithSetterIsMutable()
    {
        ProgramAnalysis a = Analyze("record Box { public int V { get; set; } }", "Box Thing = new Box();");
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
        ProgramAnalysis a = Analyze("record Hit(int Points) { public int Double() => Points * 2; }");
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
        ProgramAnalysis a = Analyze(fragment);
        a.AssertDiagnostic(Codes.DisallowedConstruct, name);
    }

    [Fact]
    public void AwaitIsDisallowed()
    {
        ProgramAnalysis a = Analyze("void L() { Func<System.Threading.Tasks.Task> f = async () => await System.Threading.Tasks.Task.Delay(1); }");
        a.AssertDiagnostic(Codes.DisallowedConstruct, "L");
    }

    [Fact]
    public void UsingAndNamespaceAreDisallowed()
    {
        ProgramAnalysis a = Analyze("using System.IO;\nint Score = 0;");
        a.AssertDiagnostic(Codes.DisallowedConstruct);
        ProgramAnalysis b = Analyzer.Analyze(ProgramSource.FromFragments(("Score", "namespace Foo { }")));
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
        ProgramAnalysis a = Analyze(fragment);
        a.AssertDiagnostic(Codes.DisallowedApi, "R");
    }

    [Fact]
    public void ComponentTablesCannotBeAliased()
    {
        ProgramAnalysis a = Analyze(Position, "void On(Written<float> DeltaTime) { Component<Vector2> p = Position; }");
        a.AssertDiagnostic(Codes.ComponentAliasing, "on Written DeltaTime");
    }

    [Fact]
    public void ComponentTablesCannotBePassedToHelpers()
    {
        ProgramAnalysis a = Analyze(Position, "int Count(Component<Vector2> c) => 0;", "int N = 0;", "void On(Written<float> DeltaTime) { N = Count(Position); }");
        a.AssertDiagnostic(Codes.ComponentAliasing, "on Written DeltaTime");
    }

    [Fact]
    public void GlobalInitializerCannotReadVariables()
    {
        ProgramAnalysis a = Analyze(Score, "int Lives = Score + 1;");
        a.AssertDiagnostic(Codes.InvalidInitializer, "Lives");
    }

    [Fact]
    public void GlobalInitializerMayCallPureHelpers()
    {
        ProgramAnalysis a = Analyze("int Lives = Start(3);", "int Start(int x) => x * 2;");
        a.AssertClean();
    }

    [Fact]
    public void GlobalWithoutInitializerIsError()
    {
        ProgramAnalysis a = Analyze("int Score;");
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
        ProgramAnalysis a = Analyzer.Analyze(ProgramSource.FromFragments(("Points", "int Score = 0;")));
        a.AssertDiagnostic(Codes.FileNameMismatch, "Points");
    }

    [Fact]
    public void OneDeclarationPerFile()
    {
        ProgramAnalysis a = Analyzer.Analyze(ProgramSource.FromFragments(("Score", "int Score = 0;\nint Lives = 3;")));
        a.AssertDiagnostic(Codes.OneDeclarationPerFile, "Score");
    }

    [Fact]
    public void SubdirectoriesAreErrors()
    {
        string dir = Directory.CreateTempSubdirectory("ripple-test-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(dir, "Score.cs"), "int Score = 0;");
            Directory.CreateDirectory(Path.Combine(dir, "nested"));
            ProgramAnalysis a = Analyzer.Analyze(ProgramSource.FromDirectory(dir));
            a.AssertDiagnostic(Codes.SubdirectoryNotAllowed);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void CompileErrorsAreReportedWithFragmentAndLine()
    {
        ProgramAnalysis a = Analyze(Score, "void L()\n{\n    Score = Nope;\n}");
        RippleDiagnostic d = a.AssertDiagnostic(Codes.CompileError, "L");
        Assert.Equal(3, d.Line);
        Assert.Contains("Nope", d.Message);
    }

}
