using Ripple.Core;
using static Ripple.Tests.Fixture;

namespace Ripple.Tests;

/// <summary>F1: one small fixture program per language rule.</summary>
public class AnalyzerTests
{
    private const string Score = "int Score = 0;";
    private const string Lives = "int Lives = 3;";
    private const string Position = "Component<Vector2> Position;";
    private const string Velocity = "Component<Vector2> Velocity;";

    /// <summary>The usual per-frame trigger.</summary>
    private const string Tick = "Written<float> DeltaTime";

    // ------------------------------------------------------------------ read/write extraction

    [Fact]
    public void SimpleRead()
    {
        var a = Analyze(Score, Lives, $"void L({Tick}) {{ Lives = Score; }}");
        a.AssertNoErrors();
        a.AssertEdges("L", reads: ["Score"], writes: ["Lives"]);
        Assert.True(a.HasEdge("Score", "L", EdgeKinds.Read));
        Assert.True(a.HasEdge("L", "Lives", EdgeKinds.Write));
        Assert.True(a.HasEdge("DeltaTime", "L", EdgeKinds.OnSet));
    }

    [Fact]
    public void SimpleWriteSets()
    {
        var a = Analyze(Score, $"void L({Tick}) {{ Score = 5; }}");
        a.AssertClean();
        a.AssertEdges("L", reads: [], writes: ["Score"]);
        Assert.Equal(WriteKind.Set, a.Listeners["L"].KindOfWrite("Score"));
        Assert.Equal("set", a.Graph.Edges.Single(e => e.Kind == EdgeKinds.Write).Mark);
    }

    [Theory]
    [InlineData("Score += 100;")]
    [InlineData("Score -= 100;")]
    [InlineData("Score++;")]
    [InlineData("++Score;")]
    [InlineData("Score--;")]
    [InlineData("--Score;")]
    [InlineData("Score += 1; Score -= 2;")]
    public void AddingOperatorsAdd(string statement)
    {
        var a = Analyze(Score, $"void L({Tick}) {{ {statement} }}");
        a.AssertClean();
        a.AssertEdges("L", reads: [], writes: ["Score"]); // an add does not read: its effect is the amount
        Assert.Equal(WriteKind.Add, a.Listeners["L"].KindOfWrite("Score"));
        Assert.Equal("add", a.Graph.Edges.Single(e => e.Kind == EdgeKinds.Write).Mark);
    }

    [Theory]
    [InlineData("Score *= 2;")]
    [InlineData("Score += 1; Score = 0;")]
    [InlineData("Score = Score + 1;")]
    [InlineData("Score <<= 1;")]
    public void OtherWritesSet(string statement)
    {
        var a = Analyze(Score, $"void L({Tick}) {{ {statement} }}");
        a.AssertClean();
        Assert.Equal(WriteKind.Set, a.Listeners["L"].KindOfWrite("Score"));
        Assert.Contains("Score", a.Listeners["L"].Reads); // X op= a in a setting function reads X
    }

    [Fact]
    public void AddsOnNonAdditiveTypesSet()
    {
        var a = Analyze("bool Flag = false;", "string Name = \"\";", "Component<string> Label;",
            $"void L({Tick}) {{ Flag |= true; Name += \"x\"; }}",
            $"void M({Tick}, ref string Label) {{ Label += \"!\"; }}");
        a.AssertClean();
        Assert.Equal(WriteKind.Set, a.Listeners["L"].KindOfWrite("Flag"));
        Assert.Equal(WriteKind.Add, a.Listeners["L"].KindOfWrite("Name")); // strings have +: concatenation merges
        Assert.Equal(WriteKind.Set, a.Listeners["M"].KindOfWrite("Label")); // a ref parameter adds the difference: strings cannot
    }

    [Fact]
    public void RefParameterAddsWhenEveryAssignmentAdds()
    {
        var a = Analyze(Position, Velocity,
            $"void Push({Tick}, ref Vector2 Velocity) {{ Velocity += Vector2.One; }}",
            $"void Move({Tick}, ref Vector2 Position, in Vector2 Velocity) {{ Position = Position + Velocity; }}");
        a.AssertClean();
        Assert.Equal(WriteKind.Add, a.Listeners["Push"].KindOfWrite("Velocity"));
        Assert.Equal(WriteKind.Set, a.Listeners["Move"].KindOfWrite("Position"));
    }

    [Fact]
    public void ScreenAddsDrawCommands()
    {
        var a = Analyze($"void Hud({Tick}) {{ Screen += Text(\"hi\", 1, 1, 10, Color.White); }}");
        a.AssertClean();
        Assert.Equal(WriteKind.Add, a.Listeners["Hud"].KindOfWrite("Screen"));
        Assert.Equal("output", a.Graph.Node("Screen")!.World);
    }

    [Fact]
    public void StructMemberAssignmentWritesWholeVariable()
    {
        var a = Analyze("Vector2 ShipPos = Vector2.Zero;", $"void L({Tick}) {{ ShipPos.X = 3; }}");
        a.AssertClean();
        a.AssertEdges("L", writes: ["ShipPos"]);
        Assert.Equal(WriteKind.Set, a.Listeners["L"].KindOfWrite("ShipPos"));
    }

    [Fact]
    public void VariablesCannotBePassedByRef()
    {
        var a = Analyze(Score, "void Bump(ref int x) { x++; }", $"void L({Tick}) {{ Bump(ref Score); }}");
        a.AssertDiagnostic(Codes.VariableByRef, "L");
    }

    [Fact]
    public void ComponentIndexReadAndWrite()
    {
        var a = Analyze(Position, Velocity, "Entity Target = default;",
            $"void L({Tick}) {{ Position[Target] = Velocity[Target]; }}");
        a.AssertClean();
        a.AssertEdges("L", reads: ["Target", "Velocity"], writes: ["Position"]);
    }

    [Fact]
    public void ComponentIndexCompoundAssignmentAdds()
    {
        var a = Analyze(Position, "Entity Target = default;", $"void L({Tick}) {{ Position[Target] += Vector2.One; }}");
        a.AssertClean();
        a.AssertEdges("L", reads: ["Target"], writes: ["Position"]);
        Assert.Equal(WriteKind.Add, a.Listeners["L"].KindOfWrite("Position"));
    }

    [Fact]
    public void ComponentHasTryGetAreReads_RemoveIsWrite()
    {
        var a = Analyze(Position, Velocity,
            $"void L({Tick}) {{ foreach (var (e, v) in Velocity) {{ if (Position.Has(e) && Position.TryGet(e, out var p) && p.X > 9) Velocity.Remove(e); }} }}");
        a.AssertClean();
        a.AssertEdges("L", reads: ["Position", "Velocity"], writes: ["Velocity"]);
    }

    [Fact]
    public void ForeachAndLinqOverComponentAreReads()
    {
        var a = Analyze(Position, Score,
            $"void L({Tick}) {{ var n = 0; foreach (var (e, p) in Position) n++; Score = n + Position.Count(p => p.Value.X > 0) + Position.Count; }}");
        a.AssertClean();
        a.AssertEdges("L", reads: ["Position"], writes: ["Score"]);
    }

    [Fact]
    public void LambdaAndLocalFunctionAccessesCountForEnclosingFunction()
    {
        var a = Analyze(Score, Lives,
            $"void L({Tick}) {{ Func<int> get = () => Lives; Action set = () => Score = get(); set(); int Twice() => Lives * 2; _ = Twice(); }}");
        a.AssertClean();
        a.AssertEdges("L", reads: ["Lives"], writes: ["Score"]);
    }

    [Fact]
    public void InputsAreWorldVariables()
    {
        var a = Analyze(Position,
            "void Spawner(bool KeySpace) { if (!KeySpace) return; var e = Spawn(); Position[e] = new Vector2(Time, ScreenWidth); }",
            $"void Killer({Tick}, Entity e, in Vector2 Position) {{ if (KeyLeft && Position.X > ScreenWidth) Destroy(e); }}");
        a.AssertClean();
        a.AssertEdges("Spawner", reads: ["ScreenWidth", "Time"], writes: ["Position"]);
        a.AssertEdges("Killer", reads: ["KeyLeft", "Position", "ScreenWidth"], writes: []);
        foreach (var input in new[] { "KeySpace", "Time", "ScreenWidth", "KeyLeft", "DeltaTime" })
        {
            Assert.Equal(NodeKinds.Variable, a.Graph.Node(input)!.Kind);
            Assert.Equal("input", a.Graph.Node(input)!.World);
        }
        Assert.Null(a.Graph.Node("Keys"));
        Assert.True(a.HasEdge("KeySpace", "Spawner", EdgeKinds.OnChange));
        Assert.True(a.HasEdge("Spawner", "Position", EdgeKinds.SpawnInit));
    }

    // ------------------------------------------------------------------ triggers

    [Fact]
    public void TriggerParameterForms()
    {
        var a = Analyze(Score, "record Hit(int Points);", "Hit LastHit = new Hit(0);",
            "void A(int Score) { }", "void B(Changed<int> Score) { }", "void C(Written<Hit> LastHit) { }",
            "void D(int Score, bool KeySpace) { }");
        a.AssertClean();
        Assert.True(a.HasEdge("Score", "A", EdgeKinds.OnChange));
        Assert.True(a.HasEdge("Score", "B", EdgeKinds.OnChange));
        Assert.True(a.HasEdge("LastHit", "C", EdgeKinds.OnSet));
        Assert.True(a.HasEdge("Score", "D", EdgeKinds.OnChange) && a.HasEdge("KeySpace", "D", EdgeKinds.OnChange));
        Assert.Equal(TriggerForm.Value, a.Listeners["A"].Triggers[0].Form);
        Assert.Equal(TriggerForm.Changed, a.Listeners["B"].Triggers[0].Form);
        Assert.Equal(TriggerForm.Written, a.Listeners["C"].Triggers[0].Form);
        Assert.Equal(TriggerMode.OnSet, a.Listeners["C"].Mode);
        // Trigger edges are not read edges.
        Assert.False(a.HasEdge("Score", "A", EdgeKinds.Read));
    }

    [Fact]
    public void ComponentTriggersNeedAnEntity()
    {
        var a = Analyze("Component<int> Hp;", "int Deaths = 0;",
            "void Die(Entity e, Written<int> Hp) { Deaths += 1; }",
            "void Broken(Written<int> Hp) { }");
        a.AssertDiagnostic(Codes.InvalidFunction, "Broken");
        Assert.DoesNotContain(a.Diagnostics, d => d.Fragment == "Die");
        Assert.True(a.Listeners["Die"].HasComponentTrigger);
        Assert.True(a.HasEdge("Hp", "Die", EdgeKinds.OnSet));
    }

    [Fact]
    public void TriggerTypeMismatchIsAnError()
    {
        var a = Analyze(Score, "void L(float Score) { }", "void M(Written<string> Score) { }");
        a.AssertDiagnostic(Codes.InvalidTrigger, "L");
        a.AssertDiagnostic(Codes.InvalidTrigger, "M");
    }

    [Fact]
    public void FunctionWithoutTriggerIsAnError()
    {
        var a = Analyze(Score, "void L() { Score = 1; }");
        var d = a.AssertDiagnostic(Codes.NoTrigger, "L");
        Assert.Equal(Severity.Error, d.Severity);
    }

    [Theory]
    [InlineData("void L(Written<int> Score, int Lives) { }")]
    [InlineData("void L(Written<int> Score, Written<int> Lives) { }")]
    public void SetAndChangeTriggersCannotBeMixed(string function)
    {
        var a = Analyze(Score, Lives, function);
        a.AssertDiagnostic(Codes.MixedTriggers, "L");
    }

    [Fact]
    public void ParametersThatAreNotTriggersMakeAHelper()
    {
        var a = Analyze(Score, "void Log(int amount) { }", "int Twice(int x) => x * 2;");
        a.AssertClean();
        Assert.True(a.Helpers.ContainsKey("Log"));
        Assert.True(a.Helpers.ContainsKey("Twice"));
        Assert.Null(a.Graph.Node("Twice"));
    }

    // ------------------------------------------------------------------ removed

    [Fact]
    public void PreviousIsRedundant()
    {
        var a = Analyze(Score, Lives, Position, Velocity,
            $"void L({Tick}) {{ Lives = Previous(Score); }}",
            $"void M({Tick}, [Previous] in Vector2 Position, ref Vector2 Velocity) {{ if (Position.X < 0) Velocity = -Velocity; }}");
        Assert.Equal(Severity.Warning, a.AssertDiagnostic(Codes.PreviousNotNeeded, "L").Severity);
        a.AssertDiagnostic(Codes.PreviousNotNeeded, "M");
        a.AssertNoErrors();
        a.AssertEdges("L", reads: ["Score"], writes: ["Lives"]);
    }

    [Fact]
    public void EventsAndKeysAreRemoved()
    {
        Analyze("Event<int> Hits;").AssertDiagnostic(Codes.EventRemoved, "Hits");
        Analyze(Score, $"void L({Tick}) {{ if (Keys.Down(Key.Left)) Score = 1; }}").AssertDiagnostic(Codes.KeysRemoved, "L");
    }

    // ------------------------------------------------------------------ declaration classification

    [Fact]
    public void DeclarationKindsAreDerivedFromShape()
    {
        var a = Analyze(Score, Position, Velocity, "record Hit(int Points);", "enum Size { Small, Large }",
            "const float Thrust = 200f;",
            $"void Integrate({Tick}, ref Vector2 Position, in Vector2 Velocity) {{ Position += Velocity * DeltaTime.Value; }}",
            "void Reset(bool KeyR) { Score = 0; }",
            "float Twice(float x) => x * 2;");
        a.AssertClean();
        Assert.Equal(NodeKinds.Variable, a.Graph.Node("Score")!.Kind);
        Assert.Null(a.Graph.Node("Score")!.Component);
        Assert.Equal(NodeKinds.Variable, a.Graph.Node("Position")!.Kind);
        Assert.True(a.Graph.Node("Position")!.Component);
        Assert.Equal("Vector2", a.Graph.Node("Position")!.Type);
        Assert.Equal(NodeKinds.Function, a.Graph.Node("Integrate")!.Kind);
        Assert.True(a.Graph.Node("Integrate")!.PerEntity);
        Assert.Equal(NodeKinds.Function, a.Graph.Node("Reset")!.Kind);
        Assert.Null(a.Graph.Node("Reset")!.PerEntity);
        Assert.Null(a.Graph.Node("Twice"));
        Assert.Null(a.Graph.Node("Hit"));
        Assert.Null(a.Graph.Node("Thrust"));
        Assert.Contains(a.Graph.Fragments, f => f is { Name: "Hit", Kind: "record" });
        Assert.Contains(a.Graph.Fragments, f => f is { Name: "Twice", Kind: "helper" });
        Assert.Contains(a.Graph.Fragments, f => f is { Name: "Reset", Kind: "function" });
    }

    [Fact]
    public void IterationParameterTypeMismatchIsError()
    {
        var a = Analyze(Position, $"void L({Tick}, ref float Position) {{ Position = 1; }}");
        Assert.True(a.HasErrors);
        Assert.Contains(a.Diagnostics, d => d.Fragment == "L" && d.IsError);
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
        var a = Analyze(Position, "void L(Written<float> DeltaTime) { var p = Position; }");
        a.AssertDiagnostic(Codes.ComponentAliasing, "L");
    }

    [Fact]
    public void ComponentTablesCannotBePassedToHelpers()
    {
        var a = Analyze(Position, "int Count(Component<Vector2> c) => 0;", "int N = 0;", "void L(Written<float> DeltaTime) { N = Count(Position); }");
        a.AssertDiagnostic(Codes.ComponentAliasing, "L");
    }

    [Fact]
    public void ListenersCannotBeCalled()
    {
        var a = Analyze(Score, "void A(Written<float> DeltaTime) { Score = 1; }", "void B(Written<float> DeltaTime) { A(DeltaTime); }");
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

    // ------------------------------------------------------------------ ordering, feedback loops, set conflicts

    [Fact]
    public void OrderFollowsTriggerEdgesOnlyWithNameTieBreak()
    {
        var a = Analyze("int A = 0;", "int B = 0;", "int C = 0;", "int D = 0;",
            $"void Zeta({Tick}) {{ A = 1; }}",   // writes A
            "void Alpha(int A) { B = A; }",      // triggers on A: after Zeta
            "void Mid(int B) { C = B + A; }",    // triggers on B, reads A (a read orders nothing)
            $"void Beta({Tick}) {{ D = A; }}");  // reads A only: free to run first
        a.AssertNoErrors();
        Assert.Equal(["Beta", "Zeta", "Alpha", "Mid"], a.Graph.Order);
    }

    [Fact]
    public void SpawnInitializationDoesNotCreateOrderingEdges()
    {
        var a = Analyze(Position, "Component<bool> Popped;",
            $"void Hits({Tick}) {{ foreach (var (e, p) in Position) if (p.X > 10) Popped[e] = true; }}",
            "void Split(Entity e, Written<bool> Popped) { var piece = Spawn(); Position[piece] = Vector2.Zero; }",
            "void Observe(Entity e, Vector2 Position) { }");
        a.AssertNoErrors();
        Assert.Contains(a.Graph.Edges, e => e is { From: "Split", To: "Position", Kind: EdgeKinds.SpawnInit });
        var order = a.Graph.Order.ToList();
        Assert.True(order.IndexOf("Hits") < order.IndexOf("Split"));
        Assert.True(order.IndexOf("Observe") < order.IndexOf("Split")); // Split only initializes Position: no edge to Observe
    }

    [Theory]
    [InlineData("Last = piece;")]                     // stored in a global
    [InlineData("Position[e] = Position[piece];")]    // a real write to another entity in the same function
    [InlineData("piece = e;")]                        // the local is reassigned
    public void SpawnInitIsARealWriteWhenTheEntityEscapes(string escape)
    {
        var a = Analyze(Position, "Component<bool> Popped;", "Entity Last = default;",
            $"void Split(Entity e, Written<bool> Popped) {{ var piece = Spawn(); Position[piece] = Vector2.Zero; {escape} }}");
        Assert.DoesNotContain("Position", a.Listeners["Split"].SpawnInitWrites);
    }

    [Fact]
    public void ThreeFunctionLoopDefersOneEdgeDeterministically()
    {
        string[] program = ["int A = 0;", "int B = 0;", "int C = 0;",
            "void P(int A) { B = A; }", "void Q(int B) { C = B; }", "void R(int C) { A = C; }"];
        var a = Analyze(program);
        a.AssertNoErrors();
        var d = a.AssertDiagnostic(Codes.DeferredTrigger);
        Assert.Equal(Severity.Info, d.Severity);
        Assert.Contains("P writes B, which triggers Q", d.Message);

        // Each edge breaks one loop; the tie goes to the first by name: A → P.
        var deferred = Assert.Single(a.Listeners.Values.SelectMany(l => l.Triggers.Select(t => (l.Name, t))), x => x.t.Deferred);
        Assert.Equal(("P", "A"), (deferred.Name, deferred.t.Variable));
        Assert.Contains(a.Graph.Edges, e => e is { From: "A", To: "P", Kind: EdgeKinds.OnChange, Deferred: true });
        Assert.Equal(["P", "Q", "R"], a.Graph.Order);

        // The same choice every time.
        for (var i = 0; i < 3; i++)
            Assert.Equal(a.Graph.ToJson(), Analyze(program).Graph.ToJson());
    }

    [Fact]
    public void TheEdgeThatBreaksTheMostLoopsIsDeferred()
    {
        // Two loops through X → G: G writes Y and Z, F triggers on Y and writes X, H triggers on Z and writes X.
        var a = Analyze("int X = 0;", "int Y = 0;", "int Z = 0;",
            "void G(int X) { Y = X; Z = X; }", "void F(int Y) { X += Y; }", "void H(int Z) { X += Z; }");
        a.AssertNoErrors();
        var deferred = Assert.Single(a.Listeners.Values.SelectMany(l => l.Triggers.Select(t => (l.Name, t))), x => x.t.Deferred);
        Assert.Equal(("G", "X"), (deferred.Name, deferred.t.Variable));
    }

    [Fact]
    public void ManySettersOfAHappeningsOnlyVariableAreAllowed()
    {
        var a = Analyze("int Ping = 0;", "int Count = 0;",
            $"void A({Tick}) {{ Ping = 1; }}", $"void B({Tick}) {{ Ping = 2; }}",
            "void C(Written<int> Ping) { Count += 1; }");
        a.AssertClean();
        Assert.Null(a.Graph.Node("Ping")!.Conflict);
    }

    [Fact]
    public void TwoSettersOfAReadVariableOnTheSamePerFrameTriggerIsAnError()
    {
        var a = Analyze(Score, "int Shown = 0;",
            $"void A({Tick}) {{ Score = 1; }}", $"void B({Tick}) {{ Score = 2; }}", $"void Show({Tick}) {{ Shown = Score; }}");
        var d = a.AssertDiagnostic(Codes.SetConflict);
        Assert.Equal(Severity.Error, d.Severity);
        Assert.Contains("A", d.Message);
        Assert.Contains("B", d.Message);
        Assert.True(a.Graph.Node("Score")!.Conflict);
    }

    [Fact]
    public void TwoSettersOnDifferentTriggersIsAWarning()
    {
        var a = Analyze(Score, "void A(bool KeyA) { Score = 1; }", "void B(bool KeyB) { Score = 2; }", "void Show(int Score) { }");
        a.AssertNoErrors();
        Assert.Equal(Severity.Warning, a.AssertDiagnostic(Codes.SetConflict).Severity);
    }

    [Fact]
    public void ASetterAndAnAdderDoNotConflict()
    {
        var a = Analyze(Score, "void Reset(bool KeyR) { Score = 0; }", "void Hit(bool KeySpace) { Score += 100; }", "void Show(int Score) { }");
        a.AssertClean();
    }

    [Fact]
    public void GraphJsonMatchesSchema()
    {
        var a = Analyze(Score, Position, Velocity,
            $"void Integrate({Tick}, ref Vector2 Position, in Vector2 Velocity) {{ Position += Velocity * DeltaTime.Value; }}",
            "void L(Changed<int> Score) { }",
            $"void M({Tick}) {{ Score += 1; }}");
        using var doc = System.Text.Json.JsonDocument.Parse(a.Graph.ToJson());
        var root = doc.RootElement;
        var nodes = root.GetProperty("nodes").EnumerateArray().ToList();
        var edges = root.GetProperty("edges").EnumerateArray().ToList();
        Assert.All(nodes, n => Assert.Contains(n.GetProperty("kind").GetString(), new[] { "variable", "function" }));
        Assert.All(edges, e => Assert.Contains(e.GetProperty("kind").GetString(), new[] { "onSet", "onChange", "read", "write", "spawnInit" }));
        Assert.Contains(nodes, n => n.GetProperty("id").GetString() == "Position" && n.GetProperty("component").GetBoolean() && n.GetProperty("type").GetString() == "Vector2");
        Assert.Contains(nodes, n => n.GetProperty("id").GetString() == "DeltaTime" && n.GetProperty("world").GetString() == "input");
        Assert.Contains(edges, e => e.GetProperty("from").GetString() == "Integrate" && e.GetProperty("to").GetString() == "Position"
                                    && e.GetProperty("kind").GetString() == "write" && e.GetProperty("mark").GetString() == "add");
        Assert.Contains(edges, e => e.GetProperty("from").GetString() == "DeltaTime" && e.GetProperty("to").GetString() == "Integrate" && e.GetProperty("kind").GetString() == "onSet");
        Assert.Contains(edges, e => e.GetProperty("from").GetString() == "Score" && e.GetProperty("to").GetString() == "L" && e.GetProperty("kind").GetString() == "onChange");
        Assert.Contains(edges, e => e.GetProperty("from").GetString() == "Velocity" && e.GetProperty("to").GetString() == "Integrate" && e.GetProperty("kind").GetString() == "read");
        Assert.Equal(3, root.GetProperty("order").GetArrayLength());
        Assert.Equal(System.Text.Json.JsonValueKind.Array, root.GetProperty("diagnostics").ValueKind);
    }
}
