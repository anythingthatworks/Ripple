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
        var offset = textWithCursor.IndexOf('|');
        Assert.True(offset >= 0, "the test text needs a | cursor");
        var text = textWithCursor.Remove(offset, 1);
        var position = SourceText.From(text).Lines.GetLinePosition(offset);
        return new LangRequest(fragment, text, 1, position.Line + 1, position.Character + 1);
    }

    /// <summary>The request at the first occurrence of <paramref name="marker"/> (plus an offset into it).</summary>
    public static LangRequest On(string fragment, string text, string marker, int into = 0, int occurrence = 0)
    {
        var offset = -1;
        for (var i = 0; i <= occurrence; i++) offset = text.IndexOf(marker, offset + 1, StringComparison.Ordinal);
        Assert.True(offset >= 0, $"'{marker}' not found in {fragment}");
        var position = SourceText.From(text).Lines.GetLinePosition(offset + into);
        return new LangRequest(fragment, text, 1, position.Line + 1, position.Character + 1);
    }

    public static string ApplyEdits(string text, IEnumerable<FragmentEdit> edits)
    {
        var source = SourceText.From(text);
        var changes = edits.Select(e => new TextChange(
            TextSpan.FromBounds(LanguageService.ToFragmentOffset(source, e.Range.Line, e.Range.Column), LanguageService.ToFragmentOffset(source, e.Range.EndLine, e.Range.EndColumn)),
            e.Text));
        return source.WithChanges(changes).ToString();
    }

    /// <summary>The program's fragments after a code action, applied the way the editor and server do.</summary>
    public static Dictionary<string, string> Apply(IReadOnlyDictionary<string, string> texts, string open, string buffer, CodeActionResult result)
    {
        Assert.Null(result.Error);
        var after = new Dictionary<string, string>(texts, StringComparer.Ordinal) { [open] = ApplyEdits(buffer, result.Edits) };
        foreach (var op in result.FileOps)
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

    // ------------------------------------------------------------------ L1: mapping, completion, signature help

    [Fact]
    public void PositionMappingHandlesTheFirstAndLastLineWithCrlf()
    {
        var text = SourceText.From("int A = 1;\r\nint B = 2;");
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
        var result = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\r\n{\r\n    var s = Sco|\r\n}\r\n"));
        var score = Assert.Single(result.Items, i => i.Label == "Score");
        Assert.Equal(new LangRange(3, 13, 3, 16), score.Range);
    }

    [Fact]
    public async Task ScoCompletesScoreAsAGlobal()
    {
        var result = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    var s = Sco|\n}\n"));
        var score = Assert.Single(result.Items, i => i.Label == "Score");
        Assert.Equal("global", score.RippleKind);
        Assert.Equal("global int", score.Detail);
        Assert.Equal("Score", result.Items[0].Label); // the program's own declarations come first
    }

    [Fact]
    public async Task ALocalDeclaredOnlyInTheUnsavedBufferIsOffered()
    {
        var result = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    var unsavedThing = 1;\n    var y = unsa|\n}\n"));
        Assert.Contains(result.Items, i => i.Label == "unsavedThing");
    }

    [Fact]
    public async Task HelpersAreNotOfferedStateOrStateChangingBuiltins()
    {
        var result = await Service.CompleteAsync(Lang.At("Probe", "float Probe(float a)\n{\n    return |\n}\n"));
        Assert.NotEmpty(result.Items);
        Assert.DoesNotContain(result.Items, i => i.RippleKind is "global" or "component" or "event" or "builtin");
        Assert.DoesNotContain(result.Items, i => i.Label is "Spawn" or "Destroy" or "Score" or "Position" or "AsteroidHits" or "DeltaTime");
        Assert.Contains(result.Items, i => i.Label == "a");
        Assert.Contains(result.Items, i => i.Label == "Heading");              // helpers are fine

        var emit = await Service.CompleteAsync(Lang.At("Probe", "float Probe(Event<int> hits)\n{\n    hits.|\n    return 0;\n}\n"));
        Assert.DoesNotContain(emit.Items, i => i.Label == "Emit");
    }

    [Fact]
    public async Task ApisThatRp015RejectsAreNeverOffered()
    {
        // The APIs AnalyzerTests.DisallowedApis uses.
        var bare = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    var r = |\n}\n"));
        Assert.DoesNotContain(bare.Items, i => i.Label is "Random" or "Console" or "DateTime" or "Environment" or "GC");
        var system = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    var r = System.|\n}\n"));
        Assert.Contains(system.Items, i => i.Label == "Math");
        Assert.DoesNotContain(system.Items, i => i.Label is "IO" or "Threading" or "Reflection" or "Diagnostics" or "Random" or "Console");
        var number = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    var r = 1.|\n}\n"));
        Assert.DoesNotContain(number.Items, i => i.Label == "GetType");
    }

    [Fact]
    public async Task KeywordsForRejectedConstructsAreNeverOffered()
    {
        var result = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    |\n}\n"));
        Assert.Contains(result.Items, i => i.Label == "foreach");
        Assert.DoesNotContain(result.Items, i => i.Label is "lock" or "unsafe" or "fixed" or "await" or "static");
    }

    [Fact]
    public async Task ListenersAreNotOfferedAsCallTargets()
    {
        var result = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    Integ|\n}\n"));
        Assert.DoesNotContain(result.Items, i => i.Label == "Integrate");
    }

    [Fact]
    public async Task PreviousOffersOnlyVariables()
    {
        var result = await Service.CompleteAsync(Lang.At("Probe", "void Probe()\n{\n    var p = Previous(|\n}\n"));
        Assert.NotEmpty(result.Items);
        Assert.All(result.Items, i => Assert.Contains(i.RippleKind, new[] { "global", "component", "event" }));
        Assert.Contains(result.Items, i => i.Label == "Score");
        Assert.Contains(result.Items, i => i.Label == "Position");
    }

    [Fact]
    public async Task MutableStateTypesAreDemotedAndImmutableOnesPromoted()
    {
        var result = await Service.CompleteAsync(Lang.At("Items", "Lis| Items = [];\n"));
        var list = Assert.Single(result.Items, i => i.Label == "List<>");
        Assert.Contains("RP008", list.Detail);
        var demoted = result.Items.Select((item, index) => (item, index)).Where(x => x.item.Detail.Contains("RP008")).Select(x => x.index).ToList();
        var kept = result.Items.Select((item, index) => (item, index)).Where(x => !x.item.Detail.Contains("RP008")).Select(x => x.index).ToList();
        if (kept.Count > 0) Assert.True(demoted.Min() > kept.Max(), "demoted items come last");
        var immutable = await Service.CompleteAsync(Lang.At("Items", "Immutable| Items = [];\n"));
        Assert.Contains(immutable.Items, i => i.Label == "ImmutableList<>");
    }

    [Fact]
    public async Task PerEntityParameterListsOfferComponents()
    {
        var result = await Service.CompleteAsync(Lang.At("Probe", "void Probe(|)\n{\n}\n"));
        Assert.Equal("Entity e", result.Items[0].Label);
        Assert.Contains(result.Items, i => i.Label == "in Vector2 Position");
        Assert.Contains(result.Items, i => i.Label == "ref Vector2 Velocity");
    }

    [Fact]
    public async Task SignatureHelpFindsTheActiveParameterByPositionAndByName()
    {
        var positional = await Service.SignatureHelpAsync(Lang.At("DrawProbe", "void DrawProbe()\n{\n    Screen += Text(\"a\", 1, |\n}\n"));
        Assert.NotNull(positional);
        var signature = positional!.Signatures[positional.ActiveSignature];
        Assert.StartsWith("DrawCommand Text(", signature.Label);
        Assert.Equal(2, positional.ActiveParameter);
        Assert.Equal("int y", signature.Parameters[2].Label);
        Assert.Equal("Top edge, in pixels.", signature.Parameters[2].Documentation);    // the built-in's /// docs

        var named = await Service.SignatureHelpAsync(Lang.At("DrawProbe", "void DrawProbe()\n{\n    Screen += Text(\"a\", fontSize: |\n}\n"));
        Assert.Equal(3, named!.ActiveParameter);

        var helper = await Service.SignatureHelpAsync(Lang.At("Probe", "void Probe()\n{\n    var v = Heading(|\n}\n"));
        Assert.Contains("float angle", helper!.Signatures[helper.ActiveSignature].Label);

        var record = await Service.SignatureHelpAsync(Lang.At("Probe", "void Probe()\n{\n    var h = new AsteroidHit(Vector2.Zero, Vector2.Zero, |\n}\n"));
        Assert.Equal(2, record!.ActiveParameter);
        Assert.Contains("Size Size", record.Signatures[record.ActiveSignature].Parameters[2].Label);
    }

    [Fact]
    public async Task WarmRequestsStayWithinTheirBudgets()
    {
        static double P95(List<double> ms) => ms.Order().ElementAt((int)Math.Ceiling(ms.Count * 0.95) - 1);
        var completion = new List<double>();
        var hover = new List<double>();
        var check = new List<double>();
        var fragments = new[] { "ShipControl", "FireBullets", "SplitAsteroids", "BulletHits", "StartWave", "Integrate", "BuildHud", "AsteroidBounce" };
        for (var round = 0; round < 3; round++)
        {
            foreach (var name in fragments)
            {
                var text = demo.Text(name);
                var middle = Lang.On(name, text, "\n", 0, Math.Min(2, text.Count(c => c == '\n') - 1));
                var sw = Stopwatch.StartNew();
                await Service.CompleteAsync(middle);
                completion.Add(sw.Elapsed.TotalMilliseconds);
                sw.Restart();
                await Service.HoverAsync(Lang.On(name, text, name, 2));
                await Service.SignatureHelpAsync(middle);
                hover.Add(sw.Elapsed.TotalMilliseconds / 2);
                sw.Restart();
                Service.Check(new LangRequest(name, text + (round == 0 ? "" : $"// {round}\n")));
                check.Add(sw.Elapsed.TotalMilliseconds);
            }
        }
        var report = $"p95 completion {P95(completion):0} ms, hover/signature {P95(hover):0} ms, check {P95(check):0} ms";
        output.WriteLine(report);
        Assert.True(P95(completion) <= 150, report);
        Assert.True(P95(hover) <= 100, report);
        Assert.True(P95(check) <= 300, report);
    }

    // ------------------------------------------------------------------ L2: check and graph preview (no running program)

    [Fact]
    public void ASecondSetterIsReportedWithItsGraphDelta()
    {
        var text = demo.Text("ScoreOnHit").Replace("    Score +=", "    GameOver = false;\n    Score +=");
        var result = Service.Check(new LangRequest("ScoreOnHit", text));
        Assert.Contains(result.Diagnostics.Concat(result.OtherDiagnostics), d => d.Code == Codes.SetConflict);
        Assert.Equal(["GameOver"], result.GraphDelta.NewConflicts);
        Assert.Contains(new EdgeKey("ScoreOnHit", "GameOver", EdgeKinds.Write), result.GraphDelta.AddedEdges);
    }

    [Fact]
    public void AnUnchangedBufferHasAnEmptyGraphDelta()
    {
        var result = Service.Check(new LangRequest("ScoreOnHit", demo.Text("ScoreOnHit")));
        Assert.True(result.GraphDelta.IsEmpty);
        Assert.Empty(result.Diagnostics);
        var summary = Assert.Single(result.Listeners);
        Assert.Equal(("ScoreOnHit", 2), (summary.Name, summary.Line));
        Assert.Equal(["Hit"], summary.Reads);         // its trigger; an add does not read Score
        Assert.Equal(["Score"], summary.Writes);
    }

    [Fact]
    public void DiagnosticsHaveRealEndPositions()
    {
        var result = Service.Check(new LangRequest("ScoreOnHit", demo.Text("ScoreOnHit").Replace("Points(Hit.Value.Size)", "Pointz(Hit.Value.Size)")));
        var error = Assert.Single(result.Diagnostics, d => d.Message.StartsWith("CS0103"));
        Assert.Equal((4, 14, 4, 20), (error.Line, error.Column, error.EndLine, error.EndColumn));
    }

    // ------------------------------------------------------------------ L3: navigation and semantic colors

    [Fact]
    public async Task DefinitionOfAHelperCallIsTheHelpersFragment()
    {
        var text = demo.Text("ShipControl");
        var locations = await Service.DefinitionAsync(Lang.On("ShipControl", text, "Heading(", 2));
        var location = Assert.Single(locations);
        Assert.Equal("Heading", location.Fragment);
        Assert.Equal(new LangRange(2, 9, 2, 16), location.Range);
    }

    [Fact]
    public async Task ReferencesToARecordMemberSpanSeveralFragments()
    {
        var text = demo.Text("AsteroidHit");
        var result = await Service.ReferencesAsync(Lang.On("AsteroidHit", text, "Size Size", 5));
        Assert.Null(result.Variable);
        var fragments = result.References.Select(r => r.Fragment).Distinct().ToList();
        Assert.Contains("ScoreOnHit", fragments);
        Assert.Contains("SplitAsteroids", fragments);
        Assert.Contains(result.References, r => r.Access == "declaration" && r.Fragment == "AsteroidHit");

        var score = await Service.ReferencesAsync(Lang.On("ScoreOnHit", demo.Text("ScoreOnHit"), "Score +=", 1));
        Assert.Equal("Score", score.Variable);
        Assert.Contains(score.References, r => r.Fragment == "ScoreOnHit" && r.Access == "write");
    }

    [Fact]
    public async Task TokensMarkWritesAndTriggers()
    {
        var text = "void ScoreOnHit(Entity e, Written<AsteroidHit> Hit)\n{\n    Score += Points(Hit.Value.Size);\n}\n";
        var result = await Service.TokensAsync(new LangRequest("ScoreOnHit", text));
        var tokens = Decode(result.Data);
        var write = Assert.Single(tokens, t => t.Line == 3 && t.Column == 5);
        Assert.Equal(("globalVariable", true, false), (result.TokenTypes[write.Type], (write.Modifiers & 1) != 0, (write.Modifiers & 2) != 0));
        var trigger = Assert.Single(tokens, t => t.Line == 1 && t.Column == 48);
        Assert.Equal(("component", false, true), (result.TokenTypes[trigger.Type], (trigger.Modifiers & 1) != 0, (trigger.Modifiers & 2) != 0));
        Assert.Contains(tokens, t => t.Line == 3 && result.TokenTypes[t.Type] == "helper");
    }

    private static List<(int Line, int Column, int Length, int Type, int Modifiers)> Decode(IReadOnlyList<int> data)
    {
        var tokens = new List<(int, int, int, int, int)>();
        int line = 0, column = 0;
        for (var i = 0; i < data.Count; i += 5)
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
        var texts = Lang.Texts(demo.Analysis);
        var formatted = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (name, text) in texts)
            formatted[name] = await Service.FormatTextAsync(new LangRequest(name, text));
        var after = Lang.Analyze(formatted);
        after.AssertNoErrors();
        static string Shape(ProgramGraph g) =>
            string.Join("|", g.Nodes.Select(n => $"{n.Id}:{n.Kind}:{n.Type}:{n.Conflict}")) + "#" +
            string.Join("|", g.Edges.Select(e => $"{e.From}>{e.To}:{e.Kind}:{e.Mark}:{e.Deferred}")) + "#" + string.Join(",", g.Order);
        Assert.Equal(Shape(demo.Analysis.Graph), Shape(after.Graph));
    }

    [Fact]
    public async Task FormattingFixesIndentationAtTheLeftMargin()
    {
        var edits = await Service.FormatAsync(new LangRequest("Probe", "void Probe()\n{\nvar x=1;\n        var y  =  2;\n}\n"));
        var formatted = Lang.ApplyEdits("void Probe()\n{\nvar x=1;\n        var y  =  2;\n}\n", edits);
        Assert.Equal("void Probe()\n{\n    var x = 1;\n    var y = 2;\n}\n", formatted);
    }
}

/// <summary>Code actions, each applied to its AnalyzerTests fixture: the diagnostic goes and none is added (C10).</summary>
public class CodeActionTests
{
    private static async Task<(LanguageService Service, ProgramAnalysis Analysis)> Start(params (string Name, string Text)[] fragments)
    {
        var analysis = Analyzer.Analyze(ProgramSource.FromFragments(fragments));
        await Task.CompletedTask;
        return (new LanguageService(new StaticContext(analysis)), analysis);
    }

    private static readonly LangRange Whole = new(1, 1, 100, 1);

    private static async Task<Dictionary<string, string>> ApplyOnly(LanguageService service, ProgramAnalysis analysis, string open, string idPrefix, string? argument = null, LangRange? range = null)
    {
        var request = new LangRequest(open, Lang.Texts(analysis)[open]);
        var actions = await service.CodeActionsAsync(request, range ?? Whole);
        var action = Assert.Single(actions, a => a.Id.StartsWith(idPrefix, StringComparison.Ordinal));
        var result = await service.ApplyCodeActionAsync(request, range ?? Whole, action.Id, argument);
        return Lang.Apply(Lang.Texts(analysis), open, request.Text, result);
    }

    private static void AssertFixed(ProgramAnalysis before, IReadOnlyDictionary<string, string> texts, string code)
    {
        var after = Lang.Analyze(texts);
        Assert.DoesNotContain(after.Diagnostics, d => d.Code == code);
        var old = before.Diagnostics.Select(d => (d.Code, d.Message)).ToHashSet();
        Assert.All(after.Diagnostics, d => Assert.Contains((d.Code, d.Message), old));
    }

    private const string Position = "Component<Vector2> Position;";
    private const string Velocity = "Component<Vector2> Velocity;";

    [Fact]
    public async Task NoTriggerFixAddsEveryFrameOrATriggerOnWhatItReads()
    {
        var (service, analysis) = await Start(("Score", "int Score = 0;"), ("Lives", "int Lives = 3;"), ("L", "void L() { Lives = Score; }"));
        analysis.AssertDiagnostic(Codes.NoTrigger, "L");
        var actions = await service.CodeActionsAsync(new LangRequest("L", "void L() { Lives = Score; }"), Whole);
        Assert.True(actions.Single(a => a.Id == "rp025-trigger:Written<float> DeltaTime").IsPreferred);
        Assert.Contains(actions, a => a.Id == "rp025-trigger:int Score" && a.Title == "Run when Score changes");
        Assert.Contains(actions, a => a.Id == "rp025-trigger:Written<int> Score");

        var everyFrame = await ApplyOnly(service, analysis, "L", "rp025-trigger:Written<float> DeltaTime");
        Assert.Equal("void L(Written<float> DeltaTime) { Lives = Score; }", everyFrame["L"]);
        AssertFixed(analysis, everyFrame, Codes.NoTrigger);
        var onChange = await ApplyOnly(service, analysis, "L", "rp025-trigger:int Score");
        Assert.Equal("void L(int Score) { Lives = Score; }", onChange["L"]);
        AssertFixed(analysis, onChange, Codes.NoTrigger);
    }

    [Fact]
    public async Task ReadToTriggerTurnsABodyReadIntoATriggerParameter()
    {
        var text = "void L(bool KeyR) { Lives = Score; }";
        var (service, analysis) = await Start(("Score", "int Score = 0;"), ("Lives", "int Lives = 3;"), ("L", text));
        analysis.AssertClean();
        var at = text.IndexOf("Score", StringComparison.Ordinal) + 1;
        var range = new LangRange(1, at, 1, at);
        var actions = await service.CodeActionsAsync(new LangRequest("L", text), range);
        Assert.Contains(actions, a => a.Id == "read-to-trigger:int Score");
        Assert.Contains(actions, a => a.Id == "read-to-trigger:Changed<int> Score");
        Assert.DoesNotContain(actions, a => a.Id == "read-to-trigger:Written<int> Score"); // it already runs on change
        var texts = await ApplyOnly(service, analysis, "L", "read-to-trigger:int Score", range: range);
        Assert.Equal("void L(int Score, bool KeyR) { Lives = Score; }", texts["L"]);
        Lang.Analyze(texts).AssertClean();

        // A function with an on-set trigger cannot take another.
        var tick = "void T(Written<float> DeltaTime) { Lives = Score; }";
        var (service2, _) = await Start(("Score", "int Score = 0;"), ("Lives", "int Lives = 3;"), ("T", tick));
        var at2 = tick.IndexOf("Score", StringComparison.Ordinal) + 1;
        Assert.DoesNotContain(await service2.CodeActionsAsync(new LangRequest("T", tick), new LangRange(1, at2, 1, at2)), a => a.Id.StartsWith("read-to-trigger:"));
    }

    [Fact]
    public async Task EventFixTurnsAnEventIntoAVariableWithWrittenTriggers()
    {
        var (service, analysis) = await Start(("Hit", "record Hit(int Points);"), ("Hits", "Event<Hit> Hits;"), ("Score", "int Score = 0;"),
            ("Fire", "void Fire(bool KeySpace) { if (KeySpace) Hits.Emit(new Hit(5)); }"),
            ("Count", "void Count()\n{\n    foreach (var h in Hits)\n        Score += h.Points;\n}\n"));
        analysis.AssertDiagnostic(Codes.EventRemoved, "Hits");
        var texts = await ApplyOnly(service, analysis, "Hits", "rp032-event:Hits");
        Assert.Equal("Hit Hits = default;", texts["Hits"]);
        Assert.Contains("if (KeySpace) Hits = new Hit(5);", texts["Fire"]);
        Assert.Contains("void Count(Written<Hit> Hits)", texts["Count"]);
        Assert.Contains("var h = Hits.Value;", texts["Count"]);
        Assert.Contains("Score += h.Points;", texts["Count"]);
        var after = Lang.Analyze(texts);
        after.AssertNoErrors();
        Assert.True(after.HasEdge("Hits", "Count", EdgeKinds.OnSet));
        Assert.True(after.HasEdge("Fire", "Hits", EdgeKinds.Write));
    }

    [Fact]
    public async Task PreviousFixRemovesARedundantPrevious()
    {
        var (service, analysis) = await Start(("Score", "int Score = 0;"), ("Lives", "int Lives = 3;"),
            ("L", "void L(Written<float> DeltaTime) { Lives = Previous(Score) + 1; }"));
        analysis.AssertDiagnostic(Codes.PreviousNotNeeded, "L");
        var texts = await ApplyOnly(service, analysis, "L", "rp031-previous");
        Assert.Equal("void L(Written<float> DeltaTime) { Lives = Score + 1; }", texts["L"]);
        AssertFixed(analysis, texts, Codes.PreviousNotNeeded);
    }

    [Fact]
    public async Task PreviousFixRemovesAPreviousAttribute()
    {
        var (service, analysis) = await Start(("Position", Position), ("Velocity", Velocity),
            ("Bounce", "void Bounce(Written<float> DeltaTime, [Previous] in Vector2 Position, ref Vector2 Velocity) { if (Position.X < 0) Velocity = -Velocity; }"));
        analysis.AssertDiagnostic(Codes.PreviousNotNeeded, "Bounce");
        var texts = await ApplyOnly(service, analysis, "Bounce", "rp031-previous");
        Assert.Contains("Written<float> DeltaTime, in Vector2 Position", texts["Bounce"]);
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
        var (service, analysis) = await Start(("Items", declaration));
        analysis.AssertDiagnostic(Codes.MutableType, "Items");
        var texts = await ApplyOnly(service, analysis, "Items", "rp008");
        Assert.Equal(expected, texts["Items"]);
        AssertFixed(analysis, texts, Codes.MutableType);
    }

    [Fact]
    public async Task FileNameFixesRenameTheDeclarationOrTheFile()
    {
        var (service, analysis) = await Start(("Points", "int Score = 0;"), ("Bump", "void Bump(Written<float> DeltaTime) { Score += 1; }"));
        analysis.AssertDiagnostic(Codes.FileNameMismatch, "Points");

        var renamed = await ApplyOnly(service, analysis, "Points", "rp003-rename-declaration");
        Assert.Equal("int Points = 0;", renamed["Points"]);
        Assert.Contains("Points += 1", renamed["Bump"]);
        AssertFixed(analysis, renamed, Codes.FileNameMismatch);

        var moved = await ApplyOnly(service, analysis, "Points", "rp003-rename-file");
        Assert.False(moved.ContainsKey("Points"));
        Assert.Equal("int Score = 0;", moved["Score"]);
        AssertFixed(analysis, moved, Codes.FileNameMismatch);
    }

    [Fact]
    public async Task MoveDeclarationFixGivesEachDeclarationItsOwnFragment()
    {
        var (service, analysis) = await Start(("Score", "int Score = 0;\nint Lives = 3;"));
        analysis.AssertDiagnostic(Codes.OneDeclarationPerFile, "Score");
        var texts = await ApplyOnly(service, analysis, "Score", "rp002-move:Lives");
        Assert.Equal("int Score = 0;\n", texts["Score"]);
        Assert.Equal("int Lives = 3;\n", texts["Lives"]);
        AssertFixed(analysis, texts, Codes.OneDeclarationPerFile);
    }

    [Fact]
    public async Task ReservedNameFixStartsARename()
    {
        var (service, analysis) = await Start(("Time", "float Time = 0;"));
        analysis.AssertDiagnostic(Codes.ReservedName, "Time");
        var request = new LangRequest("Time", "float Time = 0;");
        var action = Assert.Single(await service.CodeActionsAsync(request, Whole), a => a.Id == "rp017-rename");
        var result = await service.ApplyCodeActionAsync(request, Whole, action.Id, null);
        Assert.Equal("rename:1:7", result.Command);

        // The rename the command starts removes the diagnostic (the file moves with the declaration).
        var rename = await service.RenameAsync(new LangRequest("Time", "float Time = 0;", 1, 1, 8), "Tempo");
        Assert.Null(rename.Error);
        Assert.Equal([new FileRename("Time", "Tempo")], rename.FileRenames);
        AssertFixed(analysis, new Dictionary<string, string> { ["Tempo"] = rename.NewTexts["Time"] }, Codes.ReservedName);
    }

    [Fact]
    public async Task UnknownNameFixChangesToTheClosestName()
    {
        var (service, analysis) = await Start(("Score", "int Score = 0;"), ("Bump", "void Bump(Written<float> DeltaTime) { Scor = 1; }"));
        Assert.Contains(analysis.Diagnostics, d => d.Message.StartsWith("CS0103"));
        var texts = await ApplyOnly(service, analysis, "Bump", "unknown-name:");
        Assert.Equal("void Bump(Written<float> DeltaTime) { Score = 1; }", texts["Bump"]);
        Lang.Analyze(texts).AssertClean();
    }

    [Fact]
    public async Task ExtractHelperPassesStateInAsParameters()
    {
        var integrate = "void Integrate(Written<float> DeltaTime, ref Vector2 Position, in Vector2 Velocity)\n{\n    Position += Velocity * Time;\n}\n";
        var (service, analysis) = await Start(("Position", Position), ("Velocity", Velocity), ("Integrate", integrate));
        analysis.AssertClean();
        var start = SourceText.From(integrate).Lines.GetLinePosition(integrate.IndexOf("Velocity *", StringComparison.Ordinal));
        var end = SourceText.From(integrate).Lines.GetLinePosition(integrate.IndexOf(";", StringComparison.Ordinal));
        var selection = new LangRange(start.Line + 1, start.Character + 1, end.Line + 1, end.Character + 1);
        var texts = await ApplyOnly(service, analysis, "Integrate", "extract-helper", "Step", selection);
        Assert.Equal("Vector2 Step(Vector2 velocity, float time) => velocity * time;\n", texts["Step"]);
        Assert.Contains("Position += Step(Velocity, Time);", texts["Integrate"]);
        Lang.Analyze(texts).AssertClean();
    }

    [Fact]
    public async Task UseChaosKeysOnTheLoopVariableThePayloadAndTheWave()
    {
        var split = "void Split(Entity e, Written<Hit> Hits)\n{\n    var spin = RandomFloat();\n    for (var i = 0; i < 2; i++)\n        Spin[e] = RandomRange(0, spin + Wave);\n}\n";
        var (service, analysis) = await Start(("Hit", "record Hit(Entity Rock, Vector2 Where, int Size);"), ("Hits", "Component<Hit> Hits;"),
            ("Spin", "Component<float> Spin;"), ("Wave", "int Wave = 0;"), ("Split", split));
        Assert.Equal(2, analysis.Diagnostics.Count(d => d.Code == Codes.Randomness));
        var actions = await service.CodeActionsAsync(new LangRequest("Split", split), Whole);
        Assert.All(actions.Where(a => a.DiagnosticCode == Codes.Randomness), a => Assert.True(a.IsPreferred));

        var texts = await ApplyOnly(service, analysis, "Split", "rp023-chaos:", range: new LangRange(3, 1, 3, 40));
        Assert.Contains("var spin = Chaos(Hits.Value.Where, Hits.Value.Size, Wave, 1);", texts["Split"]); // never Rock or e: entity ids shift
        var request = new LangRequest("Split", texts["Split"]);
        var second = (await service.CodeActionsAsync(request, Whole)).Single(a => a.Id.StartsWith("rp023-chaos:", StringComparison.Ordinal));
        var result = await service.ApplyCodeActionAsync(request, Whole, second.Id, null);
        var final = Lang.ApplyEdits(texts["Split"], result.Edits);
        Assert.Contains("Spin[e] = ChaosRange(0, spin + Wave, i, Hits.Value.Where, Hits.Value.Size, 2);", final);
        texts["Split"] = final;
        AssertFixed(analysis, texts, Codes.Randomness);
    }

    [Fact]
    public async Task UseChaosFallsBackToFrameCount()
    {
        var (service, analysis) = await Start(("X", "float X = 0;"), ("Roll", "void Roll(Written<float> DeltaTime) { X = RandomFloat(); }"));
        var texts = await ApplyOnly(service, analysis, "Roll", "rp023-chaos:");
        Assert.Equal("void Roll(Written<float> DeltaTime) { X = Chaos(FrameCount, 1); }", texts["Roll"]);
        AssertFixed(analysis, texts, Codes.Randomness);
    }

    [Fact]
    public async Task SortedFixSwitchesALocalCollection()
    {
        var count = "void Tally()\n{\n    var names = ImmutableHashSet.Create(\"b\", \"a\");\n    foreach (var n in names) Total += n.Length;\n}\n";
        var (service, analysis) = await Start(("Total", "int Total = 0;"), ("Tally", count));
        analysis.AssertDiagnostic(Codes.UnstableOrder, "Tally");
        var texts = await ApplyOnly(service, analysis, "Tally", "rp024-sorted");
        Assert.Contains("ImmutableSortedSet.Create(\"b\", \"a\")", texts["Tally"]);
        AssertFixed(analysis, texts, Codes.UnstableOrder);
    }

    [Fact]
    public async Task SortedFixSwitchesAGlobalInItsOwnFragment()
    {
        var (service, analysis) = await Start(("Names", "ImmutableDictionary<string, int> Names = ImmutableDictionary<string, int>.Empty;"),
            ("Total", "int Total = 0;"), ("Tally", "void Tally(Written<float> DeltaTime) { foreach (var k in Names.Keys) Total += k.Length; }"));
        analysis.AssertDiagnostic(Codes.UnstableOrder, "Tally");
        var texts = await ApplyOnly(service, analysis, "Tally", "rp024-sorted");
        Assert.Equal("ImmutableSortedDictionary<string, int> Names = ImmutableSortedDictionary<string, int>.Empty;", texts["Names"]);
        AssertFixed(analysis, texts, Codes.UnstableOrder);
    }
}
