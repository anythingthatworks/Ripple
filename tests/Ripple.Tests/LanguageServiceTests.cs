using System.Diagnostics;
using Microsoft.CodeAnalysis.Text;
using Ripple.Core;
using Ripple.Editor;
using Ripple.Language;
using Ripple.Runtime;

namespace Ripple.Tests;

/// <summary>A language-service context over a fixed analysis (no running program).</summary>
internal sealed class StaticContext(ProgramAnalysis analysis, ILiveInfo? live = null) : IProgramContext
{
    public ProgramAnalysis Analysis => analysis;
    public int Version => 1;
    public ILiveInfo? Live => live;
}

/// <summary>One warm language service over the demo, shared by the read-only tests.</summary>
public sealed class DemoLanguage
{
    public ProgramAnalysis Analysis { get; } = Demo.Analyze();
    internal LanguageService Service { get; }

    public DemoLanguage()
    {
        Service = new LanguageService(new StaticContext(Analysis));
        Service.WarmUpAsync().GetAwaiter().GetResult();
    }

    public string Text(string fragment) => Analysis.Source.Fragments.First(f => f.Name == fragment).Text;
}

internal static class Lang
{
    /// <summary>A request whose cursor is where '|' is in the text (the '|' is removed).</summary>
    public static LangRequest At(string fragment, string textWithCursor)
    {
        int offset = textWithCursor.IndexOf('|');
        Assert.True(offset >= 0, "the test text needs a | cursor");
        string text = textWithCursor.Remove(offset, 1);
        LinePosition position = SourceText.From(text).Lines.GetLinePosition(offset);
        return new LangRequest(fragment, text, 1, position.Line + 1, position.Character + 1);
    }

    /// <summary>The request at the first occurrence of <paramref name="marker"/> (plus an offset into it).</summary>
    public static LangRequest On(string fragment, string text, string marker, int into = 0, int occurrence = 0)
    {
        int offset = -1;
        for (int i = 0; i <= occurrence; i++) offset = text.IndexOf(marker, offset + 1, StringComparison.Ordinal);
        Assert.True(offset >= 0, $"'{marker}' not found in {fragment}");
        LinePosition position = SourceText.From(text).Lines.GetLinePosition(offset + into);
        return new LangRequest(fragment, text, 1, position.Line + 1, position.Character + 1);
    }

    public static string ApplyEdits(string text, IEnumerable<FragmentEdit> edits)
    {
        SourceText source = SourceText.From(text);
        IEnumerable<TextChange> changes = edits.Select(e => new TextChange(
            TextSpan.FromBounds(LanguageService.ToFragmentOffset(source, e.Range.Line, e.Range.Column), LanguageService.ToFragmentOffset(source, e.Range.EndLine, e.Range.EndColumn)),
            e.Text));
        return source.WithChanges(changes).ToString();
    }

    /// <summary>The program's fragments after a code action, applied the way the editor and server do.</summary>
    public static Dictionary<string, string> Apply(IReadOnlyDictionary<string, string> texts, string open, string buffer, CodeActionResult result)
    {
        Assert.Null(result.Error);
        Dictionary<string, string> after = new Dictionary<string, string>(texts, StringComparer.Ordinal) { [open] = ApplyEdits(buffer, result.Edits) };
        foreach (FileOp op in result.FileOps)
        {
            switch (op.Op)
            {
                case FileOp.Write: after[op.Fragment] = op.Text!; break;
                case FileOp.Delete: after.Remove(op.Fragment); break;
                case FileOp.Rename: after[op.To!] = after[op.Fragment]; after.Remove(op.Fragment); break;
            }
        }
        return after;
    }

    public static ProgramAnalysis Analyze(IReadOnlyDictionary<string, string> texts) => Analyzer.Analyze(ProgramSource.FromFragments(texts));

    public static Dictionary<string, string> Texts(ProgramAnalysis a) => a.Source.Fragments.ToDictionary(f => f.Name, f => f.Text, StringComparer.Ordinal);
}

[Collection(TimingCollection.Name)]
public class LanguageServiceTests(DemoLanguage demo, Xunit.Abstractions.ITestOutputHelper output) : IClassFixture<DemoLanguage>
{
    private LanguageService Service => demo.Service;

    /// <summary>The demo's reaction to hits: it scores and splits asteroids.</summary>
    private const string Hits = "ScoreAndSplit";

    // ------------------------------------------------------------------ L1: mapping, completion, signature help

    [Fact]
    public void PositionMappingHandlesTheFirstAndLastLineWithCrlf()
    {
        SourceText text = SourceText.From("int A = 1;\r\nint B = 2;");
        Assert.Equal(0, LanguageService.ToFragmentOffset(text, 1, 1));
        Assert.Equal(16, LanguageService.ToFragmentOffset(text, 2, 5));                  // after "\r\n" and "int "
        Assert.Equal(new LangRange(1, 1, 1, 4), LanguageService.MapSpan(text, new TextSpan(LanguageService.Prefix, 3)));
        Assert.Equal(new LangRange(2, 5, 2, 6), LanguageService.MapSpan(text, new TextSpan(LanguageService.Prefix + 16, 1)));
        Assert.Equal(new LangRange(2, 11, 2, 11), LanguageService.MapSpan(text, new TextSpan(LanguageService.Prefix + text.Length, 0)));
        Assert.Null(LanguageService.MapSpan(text, new TextSpan(LanguageService.Prefix - 2, 1)));                  // the wrapper
        Assert.Null(LanguageService.MapSpan(text, new TextSpan(LanguageService.Prefix + text.Length, 2)));       // past the end
    }

    [Fact]
    public async Task CompletionRangesAreRightInCrlfBuffers()
    {
        CompletionResult result = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\r\n{\r\n    var s = Sco|\r\n}\r\n"));
        CompletionItemDto score = Assert.Single(result.Items, i => i.Label == "Score");
        Assert.Equal(new LangRange(3, 13, 3, 16), score.Range);
    }

    [Fact]
    public async Task ScoCompletesScoreAsAGlobal()
    {
        CompletionResult result = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    var s = Sco|\n}\n"));
        CompletionItemDto score = Assert.Single(result.Items, i => i.Label == "Score");
        Assert.Equal("global", score.RippleKind);
        Assert.Equal("global int", score.Detail);
        Assert.Equal("Score", result.Items[0].Label); // the program's own declarations come first
    }

    [Fact]
    public async Task ALocalDeclaredOnlyInTheUnsavedBufferIsOffered()
    {
        CompletionResult result = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    var unsavedThing = 1;\n    var y = unsa|\n}\n"));
        Assert.Contains(result.Items, i => i.Label == "unsavedThing");
    }

    [Fact]
    public async Task HelpersAreNotOfferedStateOrStateChangingBuiltins()
    {
        CompletionResult result = await Service.CompleteAsync(Lang.At("Probe", "float Probe(float a)\n{\n    return |\n}\n"));
        Assert.NotEmpty(result.Items);
        Assert.DoesNotContain(result.Items, i => i.RippleKind is "global" or "component" or "event" or "builtin");
        Assert.DoesNotContain(result.Items, i => i.Label is "Spawn" or "Destroy" or "Score" or "Position" or "AsteroidHits" or "DeltaTime");
        Assert.Contains(result.Items, i => i.Label == "a");
        Assert.Contains(result.Items, i => i.Label == "Heading");              // helpers are fine

        CompletionResult emit = await Service.CompleteAsync(Lang.At("Probe", "float Probe(Event<int> hits)\n{\n    hits.|\n    return 0;\n}\n"));
        Assert.DoesNotContain(emit.Items, i => i.Label == "Emit");
    }

    [Fact]
    public async Task ApisThatRp015RejectsAreNeverOffered()
    {
        // The APIs AnalyzerTests.DisallowedApis uses.
        CompletionResult bare = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    var r = |\n}\n"));
        Assert.DoesNotContain(bare.Items, i => i.Label is "Random" or "Console" or "DateTime" or "Environment" or "GC");
        CompletionResult system = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    var r = System.|\n}\n"));
        Assert.Contains(system.Items, i => i.Label == "Math");
        Assert.DoesNotContain(system.Items, i => i.Label is "IO" or "Threading" or "Reflection" or "Diagnostics" or "Random" or "Console");
        CompletionResult number = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    var r = 1.|\n}\n"));
        Assert.DoesNotContain(number.Items, i => i.Label == "GetType");
    }

    [Fact]
    public async Task KeywordsForRejectedConstructsAreNeverOffered()
    {
        CompletionResult result = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    |\n}\n"));
        Assert.Contains(result.Items, i => i.Label == "foreach");
        Assert.DoesNotContain(result.Items, i => i.Label is "lock" or "unsafe" or "fixed" or "await" or "static");
    }

    [Fact]
    public async Task ListenersAreNotOfferedAsCallTargets()
    {
        CompletionResult result = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    Integ|\n}\n"));
        Assert.DoesNotContain(result.Items, i => i.Label == "Integrate");
    }

    [Fact]
    public async Task PreviousOffersOnlyVariables()
    {
        CompletionResult result = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    var p = Previous(|\n}\n"));
        Assert.NotEmpty(result.Items);
        Assert.All(result.Items, i => Assert.Contains(i.RippleKind, new[] { "global", "component", "event" }));
        Assert.Contains(result.Items, i => i.Label == "Score");
        Assert.Contains(result.Items, i => i.Label == "Position");
    }

    [Fact]
    public async Task MutableStateTypesAreDemotedAndImmutableOnesPromoted()
    {
        CompletionResult result = await Service.CompleteAsync(Lang.At("Items", "Lis| Items = [];\n"));
        CompletionItemDto list = Assert.Single(result.Items, i => i.Label == "List<>");
        Assert.Contains("RP008", list.Detail);
        List<int> demoted = result.Items.Select((item, index) => (item, index)).Where(x => x.item.Detail.Contains("RP008")).Select(x => x.index).ToList();
        List<int> kept = result.Items.Select((item, index) => (item, index)).Where(x => !x.item.Detail.Contains("RP008")).Select(x => x.index).ToList();
        if (kept.Count > 0) Assert.True(demoted.Min() > kept.Max(), "demoted items come last");
        CompletionResult immutable = await Service.CompleteAsync(Lang.At("Items", "Immutable| Items = [];\n"));
        Assert.Contains(immutable.Items, i => i.Label == "ImmutableList<>");
    }

    [Fact]
    public async Task PerEntityParameterListsOfferComponents()
    {
        CompletionResult result = await Service.CompleteAsync(Lang.At("Probe", "void Probe(|)\n{\n}\n"));
        Assert.Equal("Entity e", result.Items[0].Label);
        Assert.Contains(result.Items, i => i.Label == "in Vector2 Position");
        Assert.Contains(result.Items, i => i.Label == "ref Vector2 Velocity");
    }

    [Fact]
    public async Task SignatureHelpFindsTheActiveParameterByPositionAndByName()
    {
        SignatureHelpResult? positional = await Service.SignatureHelpAsync(Lang.At("DrawProbe", "void DrawProbe()\n{\n    Screen += Text(\"a\", 1, |\n}\n"));
        Assert.NotNull(positional);
        SignatureDto signature = positional!.Signatures[positional.ActiveSignature];
        Assert.StartsWith("DrawCommand Text(", signature.Label);
        Assert.Equal(2, positional.ActiveParameter);
        Assert.Equal("int y", signature.Parameters[2].Label);
        Assert.Equal("Top edge, in pixels.", signature.Parameters[2].Documentation);    // the built-in's /// docs

        SignatureHelpResult? named = await Service.SignatureHelpAsync(Lang.At("DrawProbe", "void DrawProbe()\n{\n    Screen += Text(\"a\", fontSize: |\n}\n"));
        Assert.Equal(3, named!.ActiveParameter);

        SignatureHelpResult? helper = await Service.SignatureHelpAsync(Lang.At("Probe", "void Probe()\n{\n    var v = Heading(|\n}\n"));
        Assert.Contains("float angle", helper!.Signatures[helper.ActiveSignature].Label);

        SignatureHelpResult? record = await Service.SignatureHelpAsync(Lang.At("Probe", "void Probe()\n{\n    var h = new AsteroidHit(Vector2.Zero, Vector2.Zero, |\n}\n"));
        Assert.Equal(2, record!.ActiveParameter);
        Assert.Contains("Size Size", record.Signatures[record.ActiveSignature].Parameters[2].Label);
    }

    [Fact]
    public async Task WarmRequestsStayWithinTheirBudgets()
    {
        static double P95(List<double> ms) => ms.Order().ElementAt((int)Math.Ceiling(ms.Count * 0.95) - 1);
        List<double> completion = new List<double>();
        List<double> hover = new List<double>();
        List<double> check = new List<double>();
        string[] fragments = new[] { Demo.ShipControl, "FireBullets", "ScoreAndSplit", "Collisions", "StartWave", "Move", "Screen", "ShipCrash" };
        for (int round = 0; round < 3; round++)
        {
            foreach (string? name in fragments)
            {
                string text = demo.Text(name);
                LangRequest middle = Lang.On(name, text, "\n", 0, Math.Min(2, text.Count(c => c == '\n') - 1));
                Stopwatch sw = Stopwatch.StartNew();
                await Service.CompleteAsync(middle);
                completion.Add(sw.Elapsed.TotalMilliseconds);
                sw.Restart();
                await Service.HoverAsync(Lang.On(name, text, "(", 1));
                await Service.SignatureHelpAsync(middle);
                hover.Add(sw.Elapsed.TotalMilliseconds / 2);
                sw.Restart();
                Service.Check(new LangRequest(name, text + (round == 0 ? "" : $"// {round}\n")));
                check.Add(sw.Elapsed.TotalMilliseconds);
            }
        }
        string report = $"p95 completion {P95(completion):0} ms, hover/signature {P95(hover):0} ms, check {P95(check):0} ms";
        output.WriteLine(report);
        Assert.True(P95(completion) <= 150, report);
        Assert.True(P95(hover) <= 100, report);
        Assert.True(P95(check) <= 300, report);
    }

    // ------------------------------------------------------------------ L2: check and graph preview (no running program)

    [Fact]
    public void ASecondSetterIsReportedWithItsGraphDelta()
    {
        string text = demo.Text(Hits).Replace("    Score +=", "    RoundStart = 0;\n    Score +=");
        CheckResult result = Service.Check(new LangRequest(Hits, text));
        Assert.Contains(result.Diagnostics.Concat(result.OtherDiagnostics), d => d.Code == Codes.SetConflict);
        Assert.Equal(["RoundStart"], result.GraphDelta.NewConflicts);
        Assert.Contains(new EdgeKey(Hits, "RoundStart", EdgeKinds.Write), result.GraphDelta.AddedEdges);
    }

    [Fact]
    public void AnUnchangedBufferHasAnEmptyGraphDelta()
    {
        CheckResult result = Service.Check(new LangRequest(Hits, demo.Text(Hits)));
        Assert.True(result.GraphDelta.IsEmpty);
        Assert.Empty(result.Diagnostics);
        ListenerSummary summary = Assert.Single(result.Listeners);
        Assert.Equal((Hits, 2), (summary.Name, summary.Line));
        Assert.Equal(["Hit"], summary.Reads);         // its trigger; an add does not read Score
        Assert.Contains("Score", summary.Writes);
    }

    [Fact]
    public void DiagnosticsHaveRealEndPositions()
    {
        CheckResult result = Service.Check(new LangRequest(Hits, demo.Text(Hits).Replace("Points(hit.Size)", "Pointz(hit.Size)")));
        RippleDiagnostic error = Assert.Single(result.Diagnostics, d => d.Message.StartsWith("CS0103"));
        Assert.Equal((5, 14, 5, 20), (error.Line, error.Column, error.EndLine, error.EndColumn));
    }

    // ------------------------------------------------------------------ L3: navigation and semantic colors

    [Fact]
    public async Task DefinitionOfAHelperCallIsTheHelpersFragment()
    {
        string text = demo.Text(Demo.ShipControl);
        IReadOnlyList<FragmentLocation> locations = await Service.DefinitionAsync(Lang.On(Demo.ShipControl, text, "Heading(", 2));
        FragmentLocation location = Assert.Single(locations);
        Assert.Equal("Heading", location.Fragment);
        Assert.Equal(new LangRange(2, 9, 2, 16), location.Range);
    }

    [Fact]
    public async Task ReferencesToARecordMemberSpanSeveralFragments()
    {
        string text = demo.Text("AsteroidHit");
        ReferencesResult result = await Service.ReferencesAsync(Lang.On("AsteroidHit", text, "Size Size", 5));
        Assert.Null(result.Variable);
        List<string> fragments = result.References.Select(r => r.Fragment).Distinct().ToList();
        Assert.Contains(Hits, fragments);
        Assert.Contains(result.References, r => r.Access == "declaration" && r.Fragment == "AsteroidHit");

        ReferencesResult score = await Service.ReferencesAsync(Lang.On(Hits, demo.Text(Hits), "Score +=", 1));
        Assert.Equal("Score", score.Variable);
        Assert.Contains(score.References, r => r.Fragment == Hits && r.Access == "write");
    }

    [Fact]
    public async Task TokensMarkWritesAndTriggers()
    {
        string text = "void On(Entity e, Written<AsteroidHit> Hit)\n{\n    Score += Points(Hit.Value.Size);\n}\n";
        SemanticTokensResult result = await Service.TokensAsync(new LangRequest(Hits, text));
        List<(int Line, int Column, int Length, int Type, int Modifiers)> tokens = Decode(result.Data);
        (int Line, int Column, int Length, int Type, int Modifiers) write = Assert.Single(tokens, t => t.Line == 3 && t.Column == 5);
        Assert.Equal(("globalVariable", true, false), (result.TokenTypes[write.Type], (write.Modifiers & 1) != 0, (write.Modifiers & 2) != 0));
        (int Line, int Column, int Length, int Type, int Modifiers) trigger = Assert.Single(tokens, t => t.Line == 1 && t.Column == 40);
        Assert.Equal(("component", false, true), (result.TokenTypes[trigger.Type], (trigger.Modifiers & 1) != 0, (trigger.Modifiers & 2) != 0));
        Assert.Contains(tokens, t => t.Line == 3 && result.TokenTypes[t.Type] == "helper");
    }

    private static List<(int Line, int Column, int Length, int Type, int Modifiers)> Decode(IReadOnlyList<int> data)
    {
        List<(int, int, int, int, int)> tokens = new List<(int, int, int, int, int)>();
        int line = 0, column = 0;
        for (int i = 0; i < data.Count; i += 5)
        {
            column = data[i] == 0 ? column + data[i + 1] : data[i + 1];
            line += data[i];
            tokens.Add((line + 1, column + 1, data[i + 2], data[i + 3], data[i + 4]));
        }
        return tokens;
    }

    // ------------------------------------------------------------------ L4: formatting

    [Fact]
    public async Task FormattingEveryDemoFragmentLeavesTheGraphUnchanged()
    {
        Dictionary<string, string> texts = Lang.Texts(demo.Analysis);
        Dictionary<string, string> formatted = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach ((string? name, string? text) in texts)
            formatted[name] = await Service.FormatTextAsync(new LangRequest(name, text));
        ProgramAnalysis after = Lang.Analyze(formatted);
        after.AssertNoErrors();
        static string Shape(ProgramGraph g) =>
            string.Join("|", g.Nodes.Select(n => $"{n.Id}:{n.Kind}:{n.Type}:{n.Conflict}")) + "#" +
            string.Join("|", g.Edges.Select(e => $"{e.From}>{e.To}:{e.Kind}:{e.Mark}")) + "#" + string.Join(",", g.Order);
        Assert.Equal(Shape(demo.Analysis.Graph), Shape(after.Graph));
    }

    [Fact]
    public async Task FormattingFixesIndentationAtTheLeftMargin()
    {
        IReadOnlyList<FragmentEdit> edits = await Service.FormatAsync(new LangRequest("Probe", "void Probe()\n{\nvar x=1;\n        var y  =  2;\n}\n"));
        string formatted = Lang.ApplyEdits("void Probe()\n{\nvar x=1;\n        var y  =  2;\n}\n", edits);
        Assert.Equal("void Probe()\n{\n    var x = 1;\n    var y = 2;\n}\n", formatted);
    }
}

/// <summary>Code actions, each applied to its AnalyzerTests fixture: the diagnostic goes and none is added (C10).</summary>
public class CodeActionTests
{
    private static async Task<(LanguageService Service, ProgramAnalysis Analysis)> Start(params (string Name, string Text)[] fragments)
    {
        ProgramAnalysis analysis = Analyzer.Analyze(ProgramSource.FromFragments(fragments));
        await Task.CompletedTask;
        return (new LanguageService(new StaticContext(analysis)), analysis);
    }

    private static readonly LangRange Whole = new(1, 1, 100, 1);

    private static async Task<Dictionary<string, string>> ApplyOnly(LanguageService service, ProgramAnalysis analysis, string open, string idPrefix, string? argument = null, LangRange? range = null)
    {
        LangRequest request = new LangRequest(open, Lang.Texts(analysis)[open]);
        IReadOnlyList<CodeActionDto> actions = await service.CodeActionsAsync(request, range ?? Whole);
        CodeActionDto action = Assert.Single(actions, a => a.Id.StartsWith(idPrefix, StringComparison.Ordinal));
        CodeActionResult result = await service.ApplyCodeActionAsync(request, range ?? Whole, action.Id, argument);
        return Lang.Apply(Lang.Texts(analysis), open, request.Text, result);
    }

    private static void AssertFixed(ProgramAnalysis before, IReadOnlyDictionary<string, string> texts, string code)
    {
        ProgramAnalysis after = Lang.Analyze(texts);
        Assert.DoesNotContain(after.Diagnostics, d => d.Code == code);
        HashSet<(string Code, string Message)> old = before.Diagnostics.Select(d => (d.Code, d.Message)).ToHashSet();
        Assert.All(after.Diagnostics, d => Assert.Contains((d.Code, d.Message), old));
    }

    private const string Position = "Component<Vector2> Position;";
    private const string Velocity = "Component<Vector2> Velocity;";
    private const string Move = "on Written DeltaTime per Position Velocity";
    private const string Split = "on Written Hits with Entity";
    private const string Bounce = "on Written DeltaTime per Position Velocity";
    private const string EachFrame = "on Written DeltaTime";

    [Fact]
    public async Task NoTriggerFixAddsEveryFrameOrATriggerOnWhatItReads()
    {
        // A reaction without a trigger has no key yet, so its file can have any name; the fix names it after the new key.
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Score", "int Score = 0;"), ("Lives", "int Lives = 3;"), ("New", "void On() { Lives = Score; }"));
        analysis.AssertDiagnostic(Codes.NoTrigger, "New");
        IReadOnlyList<CodeActionDto> actions = await service.CodeActionsAsync(new LangRequest("New", "void On() { Lives = Score; }"), Whole);
        Assert.True(actions.Single(a => a.Id == "rp025-trigger:Written<float> DeltaTime").IsPreferred);
        Assert.Contains(actions, a => a.Id == "rp025-trigger:int Score" && a.Title == "Run when Score changes");
        Assert.Contains(actions, a => a.Id == "rp025-trigger:Written<int> Score");

        Dictionary<string, string> everyFrame = await ApplyOnly(service, analysis, "New", "rp025-trigger:Written<float> DeltaTime");
        Assert.Equal("void On(Written<float> DeltaTime) { Lives = Score; }", everyFrame["on Written DeltaTime"]);
        Assert.False(everyFrame.ContainsKey("New"));
        AssertFixed(analysis, everyFrame, Codes.NoTrigger);
        Dictionary<string, string> onChange = await ApplyOnly(service, analysis, "New", "rp025-trigger:int Score");
        Assert.Equal("void On(int Score) { Lives = Score; }", onChange["on Score"]);
        AssertFixed(analysis, onChange, Codes.NoTrigger);
    }

    [Fact]
    public async Task ReadToTriggerTurnsABodyReadIntoTheTrigger()
    {
        string text = "void On(bool KeyR) { Lives = Score; }";
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Score", "int Score = 0;"), ("Lives", "int Lives = 3;"), ("on KeyR", text));
        analysis.AssertClean();
        int at = text.IndexOf("Score", StringComparison.Ordinal) + 1;
        LangRange range = new LangRange(1, at, 1, at);
        IReadOnlyList<CodeActionDto> actions = await service.CodeActionsAsync(new LangRequest("on KeyR", text), range);
        Assert.Contains(actions, a => a.Id == "read-to-trigger:int Score" && a.Title.Contains("instead of KeyR"));
        Assert.Contains(actions, a => a.Id == "read-to-trigger:Changed<int> Score");
        Assert.Contains(actions, a => a.Id == "read-to-trigger:Written<int> Score");
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, "on KeyR", "read-to-trigger:int Score", range: range);
        Assert.Equal("void On(int Score) { Lives = Score; }", texts["on Score"]);   // one trigger: it replaces KeyR, and the file follows the key
        Assert.False(texts.ContainsKey("on KeyR"));
        Lang.Analyze(texts).AssertClean();

        // A Written trigger's name means the write, not the variable: it is not replaced.
        string tick = "void On(Written<float> DeltaTime) { Lives = Score; }";
        (LanguageService? service2, ProgramAnalysis _) = await Start(("Score", "int Score = 0;"), ("Lives", "int Lives = 3;"), ("on Written DeltaTime", tick));
        int at2 = tick.IndexOf("Score", StringComparison.Ordinal) + 1;
        Assert.DoesNotContain(await service2.CodeActionsAsync(new LangRequest("on Written DeltaTime", tick), new LangRange(1, at2, 1, at2)), a => a.Id.StartsWith("read-to-trigger:"));
    }

    [Fact]
    public async Task MergeFixPutsSameKeyReactionsInOneBlock()
    {
        const string first = "// Score\nvoid On(Written<float> DeltaTime, ref Vector2 Position)\n{\n    Score += 1;\n}\n";
        const string second = "void On(Written<float> DeltaTime, in Vector2 Position)\n{\n    if (Position.X > 10) return;\n    Lives = (int)Position.Y;\n}\n";
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Position", Position), ("Score", "int Score = 0;"), ("Lives", "int Lives = 3;"),
            ("on Written DeltaTime per Position", first), ("Copy", second));
        Assert.Equal(2, analysis.Diagnostics.Count(d => d.Code == Codes.DuplicateKey));
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, "Copy", "rp036-merge");
        Assert.False(texts.ContainsKey("Copy"));
        string merged = texts["on Written DeltaTime per Position"];
        Assert.Contains("void On(Written<float> DeltaTime, ref Vector2 Position)", merged);     // ref wins over in
        Assert.Contains("goto after", merged);                                                   // the first body's return only ends it
        Assert.Contains("Lives = (int)Position.Y;", merged);
        ProgramAnalysis after = Lang.Analyze(texts);
        after.AssertClean();
        Assert.Single(after.Listeners);

        using RippleRuntime rt = new Ripple.Runtime.RippleRuntime(Ripple.Compiler.ProgramCompiler.Compile(ProgramSource.FromFragments(texts)).Program!, new() { ThrowOnListenerError = true });
        rt.SpawnNow(new Dictionary<string, string> { ["Position"] = """{"X":20,"Y":7}""" });
        rt.Frame();
        Assert.Equal((1, 3), (rt.GetGlobal<int>("Score"), rt.GetGlobal<int>("Lives")));          // "Copy" sorts first; its return did not skip the other body
    }

    [Fact]
    public async Task LoopFixWaitsAFrameAtTheChosenLink()
    {
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("X", "int X = 0;"), ("Y", "int Y = 0;"), ("Double", "int Double => X * 2;"),
            ("on Double", "void On(int Double) { Y += 1; }"), ("on Y", "void On(int Y) { if (Y < 5) X += 1; }"));
        analysis.AssertDiagnostic(Codes.TriggerLoop);
        IReadOnlyList<CodeActionDto> actions = await service.CodeActionsAsync(new LangRequest("on Y", "void On(int Y) { if (Y < 5) X += 1; }"), Whole);
        Assert.Equal(2, actions.Count(a => a.Id.StartsWith("rp030-next:", StringComparison.Ordinal)));      // one per link
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, "on Y", "rp030-next:on Y");
        Assert.Equal("void On(Next<int> Y) { if (Y < 5) X += 1; }", texts["on Next Y"]);
        Assert.False(texts.ContainsKey("on Y"));
        Lang.Analyze(texts).AssertClean();
    }

    [Fact]
    public async Task AReactionThatOnlyComputesAVariableBecomesItsDefinition()
    {
        string text = "void On(int Lives) { Over = Lives <= 0; }";
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Lives", "int Lives = 3;"), ("Over", "// Out of lives.\nbool Over = false;"), ("on Lives", text));
        analysis.AssertClean();
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, "on Lives", "reaction-to-definition");
        Assert.Equal("// Out of lives.\nbool Over => Lives <= 0;\n", texts["Over"]);
        Assert.False(texts.ContainsKey("on Lives"));
        ProgramAnalysis after = Lang.Analyze(texts);
        after.AssertClean();
        Assert.True(after.HasEdge("Lives", "Over", EdgeKinds.Defines));
    }

    [Fact]
    public async Task SeveralTriggersBecomeOneCombiningDefinition()
    {
        string text = "void On(int A, bool B)\n{\n    if (B) Sum = A;\n}\n";
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("A", "int A = 0;"), ("B", "bool B = false;"), ("Sum", "int Sum = 0;"), ("Both", text));
        analysis.AssertDiagnostic(Codes.MixedTriggers, "Both");
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, "Both", "combine-triggers");
        Assert.Contains("(int A, bool B) AAndB => (A, B);", texts["AAndB"]);
        string reaction = texts["on AAndB"];
        Assert.Contains("void On((int A, bool B) AAndB)", reaction);
        Assert.Contains("(int A, bool B) = AAndB;", reaction);
        Lang.Analyze(texts).AssertNoErrors();
    }

    [Fact]
    public async Task EventFixTurnsAnEventIntoAVariableWithWrittenTriggers()
    {
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Hit", "record Hit(int Points);"), ("Hits", "Event<Hit> Hits;"), ("Score", "int Score = 0;"),
            ("on KeySpace", "void On(bool KeySpace) { if (KeySpace) Hits.Emit(new Hit(5)); }"),
            ("Count", "void On()\n{\n    foreach (Hit h in Hits)\n        Score += h.Points;\n}\n"));
        analysis.AssertDiagnostic(Codes.EventRemoved, "Hits");
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, "Hits", "rp032-event:Hits");
        Assert.Equal("Hit Hits = default;", texts["Hits"]);
        Assert.Contains("if (KeySpace) Hits = new Hit(5);", texts["on KeySpace"]);
        Assert.Contains("void On(Written<Hit> Hits)", texts["on Written Hits"]);   // named after its new key
        Assert.Contains("Hit h = Hits.Value;", texts["on Written Hits"]);
        Assert.Contains("Score += h.Points;", texts["on Written Hits"]);
        ProgramAnalysis after = Lang.Analyze(texts);
        after.AssertNoErrors();
        Assert.True(after.HasEdge("Hits", "on Written Hits", EdgeKinds.Trigger));
        Assert.True(after.HasEdge("on KeySpace", "Hits", EdgeKinds.Write));
    }

    [Fact]
    public async Task PreviousFixRemovesARedundantPrevious()
    {
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Score", "int Score = 0;"), ("Lives", "int Lives = 3;"),
            ("on Written DeltaTime", "void On(Written<float> DeltaTime) { Lives = Previous(Score) + 1; }"));
        analysis.AssertDiagnostic(Codes.PreviousNotNeeded, "on Written DeltaTime");
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, "on Written DeltaTime", "rp031-previous");
        Assert.Equal("void On(Written<float> DeltaTime) { Lives = Score + 1; }", texts["on Written DeltaTime"]);
        AssertFixed(analysis, texts, Codes.PreviousNotNeeded);
    }

    [Fact]
    public async Task PreviousFixRemovesAPreviousAttribute()
    {
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Position", Position), ("Velocity", Velocity),
            (Bounce, "void On(Written<float> DeltaTime, [Previous] in Vector2 Position, ref Vector2 Velocity) { if (Position.X < 0) Velocity = -Velocity; }"));
        analysis.AssertDiagnostic(Codes.PreviousNotNeeded, Bounce);
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, Bounce, "rp031-previous");
        Assert.Contains("Written<float> DeltaTime, in Vector2 Position", texts[Bounce]);
        AssertFixed(analysis, texts, Codes.PreviousNotNeeded);
    }

    [Theory]
    [InlineData("System.Collections.Generic.List<int> Items = new();", "ImmutableList<int> Items = [];")]
    [InlineData("System.Collections.Generic.List<int> Items = new() { 1, 2 };", "ImmutableList<int> Items = [1, 2];")]
    [InlineData("int[] Items = new int[3];", "ImmutableArray<int> Items = [];")]
    [InlineData("Component<System.Collections.Generic.List<int>> Items;", "Component<ImmutableList<int>> Items;")]
    [InlineData("System.Collections.Generic.Dictionary<string, int> Items = new();", "ImmutableDictionary<string, int> Items = ImmutableDictionary<string, int>.Empty;")]
    public async Task MutableTypeFixUsesTheImmutableEquivalent(string declaration, string expected)
    {
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Items", declaration));
        analysis.AssertDiagnostic(Codes.MutableType, "Items");
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, "Items", "rp008");
        Assert.Equal(expected, texts["Items"]);
        AssertFixed(analysis, texts, Codes.MutableType);
    }

    [Fact]
    public async Task FileNameFixesRenameTheDeclarationOrTheFile()
    {
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Points", "int Score = 0;"), (EachFrame, "void On(Written<float> DeltaTime) { Score += 1; }"));
        analysis.AssertDiagnostic(Codes.FileNameMismatch, "Points");

        Dictionary<string, string> renamed = await ApplyOnly(service, analysis, "Points", "rp003-rename-declaration");
        Assert.Equal("int Points = 0;", renamed["Points"]);
        Assert.Contains("Points += 1", renamed[EachFrame]);
        AssertFixed(analysis, renamed, Codes.FileNameMismatch);

        Dictionary<string, string> moved = await ApplyOnly(service, analysis, "Points", "rp003-rename-file");
        Assert.False(moved.ContainsKey("Points"));
        Assert.Equal("int Score = 0;", moved["Score"]);
        AssertFixed(analysis, moved, Codes.FileNameMismatch);
    }

    [Fact]
    public async Task MoveDeclarationFixGivesEachDeclarationItsOwnFragment()
    {
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Score", "int Score = 0;\nint Lives = 3;"));
        analysis.AssertDiagnostic(Codes.OneDeclarationPerFile, "Score");
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, "Score", "rp002-move:Lives");
        Assert.Equal("int Score = 0;\n", texts["Score"]);
        Assert.Equal("int Lives = 3;\n", texts["Lives"]);
        AssertFixed(analysis, texts, Codes.OneDeclarationPerFile);
    }

    [Fact]
    public async Task ReservedNameFixStartsARename()
    {
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Time", "float Time = 0;"));
        analysis.AssertDiagnostic(Codes.ReservedName, "Time");
        LangRequest request = new LangRequest("Time", "float Time = 0;");
        CodeActionDto action = Assert.Single(await service.CodeActionsAsync(request, Whole), a => a.Id == "rp017-rename");
        CodeActionResult result = await service.ApplyCodeActionAsync(request, Whole, action.Id, null);
        Assert.Equal("rename:1:7", result.Command);

        // The rename the command starts removes the diagnostic (the file moves with the declaration).
        RenameResult rename = await service.RenameAsync(new LangRequest("Time", "float Time = 0;", 1, 1, 8), "Tempo");
        Assert.Null(rename.Error);
        Assert.Equal([new FileRename("Time", "Tempo")], rename.FileRenames);
        AssertFixed(analysis, new Dictionary<string, string> { ["Tempo"] = rename.NewTexts["Time"] }, Codes.ReservedName);
    }

    [Fact]
    public async Task UnknownNameFixChangesToTheClosestName()
    {
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Score", "int Score = 0;"), (EachFrame, "void On(Written<float> DeltaTime) { Scor = 1; }"));
        Assert.Contains(analysis.Diagnostics, d => d.Message.StartsWith("CS0103"));
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, EachFrame, "unknown-name:");
        Assert.Equal("void On(Written<float> DeltaTime) { Score = 1; }", texts[EachFrame]);
        Lang.Analyze(texts).AssertClean();
    }

    [Fact]
    public async Task ExtractHelperPassesStateInAsParameters()
    {
        string integrate = "void On(Written<float> DeltaTime, ref Vector2 Position, in Vector2 Velocity)\n{\n    Position += Velocity * Time;\n}\n";
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Position", Position), ("Velocity", Velocity), (Move, integrate));
        analysis.AssertClean();
        LinePosition start = SourceText.From(integrate).Lines.GetLinePosition(integrate.IndexOf("Velocity *", StringComparison.Ordinal));
        LinePosition end = SourceText.From(integrate).Lines.GetLinePosition(integrate.IndexOf(";", StringComparison.Ordinal));
        LangRange selection = new LangRange(start.Line + 1, start.Character + 1, end.Line + 1, end.Character + 1);
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, Move, "extract-helper", "Step", selection);
        Assert.Equal("Vector2 Step(Vector2 velocity, float time) => velocity * time;\n", texts["Step"]);
        Assert.Contains("Position += Step(Velocity, Time);", texts[Move]);
        Lang.Analyze(texts).AssertClean();
    }

    [Fact]
    public async Task UseChaosKeysOnTheLoopVariableThePayloadAndTheWave()
    {
        string split = "void On(Entity e, Written<Hit> Hits)\n{\n    var spin = RandomFloat();\n    for (var i = 0; i < 2; i++)\n        Spin[e] = RandomRange(0, spin + Wave);\n}\n";
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Hit", "record Hit(Entity Rock, Vector2 Where, int Size);"), ("Hits", "Component<Hit> Hits;"),
            ("Spin", "Component<float> Spin;"), ("Wave", "int Wave = 0;"), (Split, split));
        Assert.Equal(2, analysis.Diagnostics.Count(d => d.Code == Codes.Randomness));
        IReadOnlyList<CodeActionDto> actions = await service.CodeActionsAsync(new LangRequest(Split, split), Whole);
        Assert.All(actions.Where(a => a.DiagnosticCode == Codes.Randomness), a => Assert.True(a.IsPreferred));

        Dictionary<string, string> texts = await ApplyOnly(service, analysis, Split, "rp023-chaos:", range: new LangRange(3, 1, 3, 40));
        Assert.Contains("var spin = Chaos(Hits.Value.Where, Hits.Value.Size, Wave, 1);", texts[Split]); // never Rock or e: entity ids shift
        LangRequest request = new LangRequest(Split, texts[Split]);
        CodeActionDto second = (await service.CodeActionsAsync(request, Whole)).Single(a => a.Id.StartsWith("rp023-chaos:", StringComparison.Ordinal));
        CodeActionResult result = await service.ApplyCodeActionAsync(request, Whole, second.Id, null);
        string final = Lang.ApplyEdits(texts[Split], result.Edits);
        Assert.Contains("Spin[e] = ChaosRange(0, spin + Wave, i, Hits.Value.Where, Hits.Value.Size, 2);", final);
        texts[Split] = final;
        AssertFixed(analysis, texts, Codes.Randomness);
    }

    [Fact]
    public async Task UseChaosFallsBackToFrameCount()
    {
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("X", "float X = 0;"), (EachFrame, "void On(Written<float> DeltaTime) { X = RandomFloat(); }"));
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, EachFrame, "rp023-chaos:");
        Assert.Equal("void On(Written<float> DeltaTime) { X = Chaos(FrameCount, 1); }", texts[EachFrame]);
        AssertFixed(analysis, texts, Codes.Randomness);
    }

    [Fact]
    public async Task SortedFixSwitchesALocalCollection()
    {
        string count = "void On()\n{\n    ImmutableHashSet<string> names = ImmutableHashSet.Create(\"b\", \"a\");\n    foreach (string n in names) Total += n.Length;\n}\n";
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Total", "int Total = 0;"), ("Tally", count));
        analysis.AssertDiagnostic(Codes.UnstableOrder, "Tally");
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, "Tally", "rp024-sorted");
        Assert.Contains("ImmutableSortedSet.Create(\"b\", \"a\")", texts["Tally"]);
        AssertFixed(analysis, texts, Codes.UnstableOrder);
    }

    [Fact]
    public async Task ExplicitTypeFixWritesTheTypeOfEveryVar()
    {
        string text = "void On(Written<float> DeltaTime)\n{\n    var n = 0;\n    foreach (var (e, p) in Position) n += (int)p.X;\n    var (a, _) = (1f, \"x\");\n    Total = n + (int)a;\n}\n";
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Position", Position), ("Total", "int Total = 0;"), ("on Written DeltaTime", text));
        Assert.Equal(3, analysis.Diagnostics.Count(d => d.Code == Codes.ImplicitType));
        Assert.Contains(analysis.Diagnostics, d => d.Code == Codes.ImplicitType && d.Message.Contains("'int'"));
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, "on Written DeltaTime", "rp047-all");
        Assert.Contains("    int n = 0;", texts["on Written DeltaTime"]);
        Assert.Contains("foreach ((Entity e, Vector2 p) in Position)", texts["on Written DeltaTime"]);
        Assert.Contains("(float a, string _) = (1f, \"x\");", texts["on Written DeltaTime"]);
        AssertFixed(analysis, texts, Codes.ImplicitType);
    }

    [Fact]
    public async Task SortedFixSwitchesAGlobalInItsOwnFragment()
    {
        (LanguageService? service, ProgramAnalysis? analysis) = await Start(("Names", "ImmutableDictionary<string, int> Names = ImmutableDictionary<string, int>.Empty;"),
            ("Total", "int Total = 0;"), (EachFrame, "void On(Written<float> DeltaTime) { foreach (var k in Names.Keys) Total += k.Length; }"));
        analysis.AssertDiagnostic(Codes.UnstableOrder, EachFrame);
        Dictionary<string, string> texts = await ApplyOnly(service, analysis, EachFrame, "rp024-sorted");
        Assert.Equal("ImmutableSortedDictionary<string, int> Names = ImmutableSortedDictionary<string, int>.Empty;", texts["Names"]);
        AssertFixed(analysis, texts, Codes.UnstableOrder);
    }
}
