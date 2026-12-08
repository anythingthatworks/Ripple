using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Host.Mef;
using Microsoft.CodeAnalysis.Text;
using Ripple.Core;

namespace Ripple.Language;

/// <summary>
/// IDE services for Ripple fragments: completion, signature help, hovers, live diagnostics, navigation, rename, code
/// actions and formatting (CODE_EDITING_SPEC). Roslyn does the C# work over a workspace that mirrors the analyzer's
/// compilation; Ripple's rules adjust the answers. Every request carries the open fragment's full unsaved text and is
/// answered from an immutable snapshot, so nothing is stored between requests and nothing is ever written.
/// </summary>
public sealed partial class LanguageService
{
    private readonly IProgramContext _context;
    private readonly AdhocWorkspace _workspace;
    private volatile Model _model;
    private readonly ConcurrentDictionary<string, ProgramAnalysis> _analyses = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _analysisOrder = new();

    /// <summary>The solution for the program on disk, with the fragment documents and the prelude.</summary>
    private sealed record Model(Solution Solution, ProjectId Project, IReadOnlyDictionary<string, DocumentId> Documents,
        IReadOnlyDictionary<string, string> Texts, ProgramAnalysis Analysis, int Version, DocumentId Declarations, string DeclarationsText);

    public LanguageService(IProgramContext context)
    {
        _context = context;
        _workspace = new AdhocWorkspace(MefHostServices.Create(MefHostServices.DefaultAssemblies));
        _model = Build();
    }

    /// <summary>True once <see cref="WarmUpAsync"/> has run (the first real request is then fast).</summary>
    public bool Ready { get; private set; }

    public int ProgramVersion => _context.Version;

    /// <summary>Rebuilds the solution from the program on disk. Called after every reload; requests in flight keep the old one.</summary>
    public void Rebuild()
    {
        _model = Build();
        _analyses.Clear();
    }

    private Model Build()
    {
        ProgramAnalysis analysis = _context.Analysis;
        ProjectId projectId = ProjectId.CreateNewId("RippleProgram");
        ProjectInfo info = ProjectInfo.Create(projectId, VersionStamp.Create(), "RippleProgram", "RippleProgram", LanguageNames.CSharp,
            compilationOptions: RoslynSetup.CompilationOptions, parseOptions: RoslynSetup.ParseOptions,
            metadataReferences: RoslynSetup.References);
        // Solutions are only ever derived from the workspace's empty one, never applied back, so each build starts clean.
        Solution solution = _workspace.CurrentSolution
            .AddProject(info)
            .AddDocument(DocumentId.CreateNewId(projectId, "<prelude>"), "<prelude>.cs", SourceText.From(RoslynSetup.Prelude, Encoding.UTF8));
        Dictionary<string, DocumentId> documents = new Dictionary<string, DocumentId>(StringComparer.Ordinal);
        Dictionary<string, string> texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (Fragment fragment in analysis.Source.Fragments)
        {
            DocumentId id = DocumentId.CreateNewId(projectId, fragment.Name);
            solution = solution.AddDocument(id, fragment.Name + ".cs", SourceText.From(Wrap(analysis.Mangler.Apply(fragment.Name, fragment.Text)), Encoding.UTF8), filePath: fragment.Name + ".cs");
            documents[fragment.Name] = id;
            texts[fragment.Name] = fragment.Text;
        }
        DocumentId declarations = DocumentId.CreateNewId(projectId, "<definitions>");
        string declarationsText = analysis.DeclarationsTree.ToString();
        solution = solution.AddDocument(declarations, DefinitionsPath, SourceText.From(declarationsText, Encoding.UTF8), filePath: DefinitionsPath);
        return new Model(solution, projectId, documents, texts, analysis, _context.Version, declarations, declarationsText);
    }

    /// <summary>Runs one completion and one hover in the background so Roslyn's first, slow request happens before the user's.</summary>
    public async Task WarmUpAsync(CancellationToken ct = default)
    {
        try
        {
            Model model = _model;
            string? first = model.Texts.Keys.OrderBy(n => n, StringComparer.Ordinal).FirstOrDefault();
            if (first is not null)
            {
                string text = model.Texts[first];
                await CompleteAsync(new LangRequest(first, text, 0, 1, 1), ct);
                await HoverAsync(new LangRequest(first, text, 0, 1, 1), ct);
                await SignatureHelpAsync(new LangRequest(first, text, 0, 1, 1), ct);
                Check(new LangRequest(first, text));
            }
        }
        finally
        {
            Ready = true;
        }
    }

    // ------------------------------------------------------------------ snapshots and positions

    internal static string Wrap(string text) => Analyzer.WrapperPrefix + text + Analyzer.WrapperSuffix;

    internal static int Prefix => Analyzer.WrapperPrefix.Length;

    /// <summary>The document that declares defined variables (the analyzer's <c>&lt;definitions&gt;</c> tree).</summary>
    internal const string DefinitionsPath = "<definitions>.cs";

    /// <summary>
    /// The solution with the open fragment's buffer applied, plus the mapping between fragment positions (1-based line and
    /// column, CRLF-aware through <see cref="SourceText.Lines"/>) and document offsets.
    /// </summary>
    internal sealed class Snapshot
    {
        public required Solution Solution { get; init; }
        public required Document Document { get; init; }
        public required string Fragment { get; init; }
        public required string Text { get; init; }
        public required SourceText FragmentText { get; init; }
        public required IReadOnlyDictionary<string, DocumentId> Documents { get; init; }
        public required ProgramAnalysis DiskAnalysis { get; init; }
        public required IReadOnlyDictionary<string, string> DiskTexts { get; init; }

        /// <summary>The internal names in this snapshot's documents; anything shown to the user goes through <see cref="Mangler.Unmangle"/>.</summary>
        public required Mangler Mangler { get; init; }

        /// <summary>Document offset of a 1-based fragment position (clamped to the fragment).</summary>
        public int ToDocument(int line, int column) => Prefix + ToFragmentOffset(FragmentText, line, column);

        public LangRange? ToRange(TextSpan documentSpan) => MapSpan(FragmentText, documentSpan);

        /// <summary>The fragment span within the document.</summary>
        public TextSpan FragmentSpan => new(Prefix, Text.Length);

        public string? FragmentOf(DocumentId id) => Documents.FirstOrDefault(d => d.Value == id).Key;
    }

    internal static int ToFragmentOffset(SourceText text, int line, int column)
    {
        if (text.Lines.Count == 0) return 0;
        TextLine l = text.Lines[Math.Clamp(line - 1, 0, text.Lines.Count - 1)];
        return Math.Clamp(l.Start + Math.Max(0, column - 1), l.Start, l.End);
    }

    /// <summary>A document span as a fragment range, or null if any of it lies in the prelude or the wrapper.</summary>
    internal static LangRange? MapSpan(SourceText fragmentText, TextSpan documentSpan)
    {
        int start = documentSpan.Start - Prefix;
        int end = documentSpan.End - Prefix;
        if (start < 0 || end > fragmentText.Length || end < start) return null;
        LinePosition a = fragmentText.Lines.GetLinePosition(start);
        LinePosition b = fragmentText.Lines.GetLinePosition(end);
        return new LangRange(a.Line + 1, a.Character + 1, b.Line + 1, b.Character + 1);
    }

    /// <summary>The range of a document span in whichever fragment document it lies, or null outside every fragment.</summary>
    internal static FragmentLocation? MapLocation(Snapshot snap, Document? document, TextSpan span)
    {
        if (document is null || snap.FragmentOf(document.Id) is not { } fragment) return null;
        SourceText text = fragment == snap.Fragment ? snap.FragmentText : SourceText.From(snap.TextOf(fragment));
        return MapSpan(text, span) is { } range ? new FragmentLocation(fragment, range) : null;
    }

    internal Snapshot Take(LangRequest request)
    {
        Model model = _model;
        Solution solution = model.Solution;
        IReadOnlyDictionary<string, DocumentId> documents = model.Documents;
        // The documents mirror the analyzer's compilation: reactions and definitions under their internal names (the same
        // length, so positions are unchanged) and the declarations of defined variables (REACTIONS_SPEC, D90).
        Mangler mangler = ManglerFor(model, request.Fragment, request.Text);
        SourceText wrapped = SourceText.From(Wrap(mangler.Apply(request.Fragment, request.Text)), Encoding.UTF8);
        DocumentId id;
        if (documents.TryGetValue(request.Fragment, out DocumentId? existing))
        {
            id = existing;
            solution = solution.WithDocumentText(id, wrapped);
        }
        else
        {
            // A fragment created since the last rebuild: add it to this snapshot only. It may renumber the others.
            id = DocumentId.CreateNewId(model.Project, request.Fragment);
            solution = solution.AddDocument(id, request.Fragment + ".cs", wrapped, filePath: request.Fragment + ".cs");
            foreach ((string? name, DocumentId? docId) in documents)
                solution = solution.WithDocumentText(docId, SourceText.From(Wrap(mangler.Apply(name, model.Texts[name])), Encoding.UTF8));
            documents = new Dictionary<string, DocumentId>(documents, StringComparer.Ordinal) { [request.Fragment] = id };
        }
        string declarations = mangler.DeclarationsTree(model.Analysis.Variables.Values.Where(v => !v.IsDefined).Select(v => v.Name));
        if (declarations != model.DeclarationsText)
            solution = solution.WithDocumentText(model.Declarations, SourceText.From(declarations, Encoding.UTF8));
        return new Snapshot
        {
            Solution = solution,
            Document = solution.GetDocument(id)!,
            Fragment = request.Fragment,
            Text = request.Text,
            FragmentText = SourceText.From(request.Text),
            Documents = documents,
            DiskAnalysis = model.Analysis,
            DiskTexts = model.Texts,
            Mangler = mangler,
        };
    }

    private (int Version, string Fragment, string Hash, Mangler Mangler)? _lastMangler;

    /// <summary>The internal names with one fragment's buffer in place of its disk text (the disk plan when it is unchanged).</summary>
    private Mangler ManglerFor(Model model, string fragment, string text)
    {
        if (model.Texts.TryGetValue(fragment, out string? disk) && disk == text) return model.Analysis.Mangler;
        string hash = Hash(text);
        if (_lastMangler is { } last && last.Version == model.Version && last.Fragment == fragment && last.Hash == hash) return last.Mangler;
        Dictionary<string, string> texts = new Dictionary<string, string>(model.Texts, StringComparer.Ordinal) { [fragment] = text };
        Mangler mangler = Mangler.Plan(texts);
        _lastMangler = (model.Version, fragment, hash, mangler);
        return mangler;
    }

    // ------------------------------------------------------------------ Ripple analysis of a buffer (cached)

    /// <summary>
    /// The full Ripple analysis of the program with the open fragment replaced by its buffer. Cached by a hash of the
    /// buffer, so check, tokens and code actions on the same text analyze once.
    /// </summary>
    internal ProgramAnalysis AnalyzeBuffer(string fragment, string text)
    {
        Model model = _model;
        string key = $"{model.Version}:{fragment}:{Hash(text)}";
        if (_analyses.TryGetValue(key, out ProgramAnalysis? cached)) return cached;
        ProgramAnalysis analysis = AnalyzeWith(model.Texts, new Dictionary<string, string?> { [fragment] = text });
        if (_analyses.TryAdd(key, analysis))
        {
            _analysisOrder.Enqueue(key);
            while (_analysisOrder.Count > 16 && _analysisOrder.TryDequeue(out string? old)) _analyses.TryRemove(old, out _);
        }
        return analysis;
    }

    /// <summary>Analyzes the program on disk with some fragments replaced (null text removes one).</summary>
    internal static ProgramAnalysis AnalyzeWith(IReadOnlyDictionary<string, string> disk, IReadOnlyDictionary<string, string?> changes)
    {
        Dictionary<string, string> texts = new Dictionary<string, string>(disk, StringComparer.Ordinal);
        foreach ((string? name, string? text) in changes)
        {
            if (text is null) texts.Remove(name);
            else texts[name] = text;
        }
        return Analyzer.Analyze(ProgramSource.FromFragments(texts));
    }

    internal IReadOnlyDictionary<string, string> DiskTexts => _model.Texts;

    private static string Hash(string text) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(text)));
}

internal static class SnapshotExtensions
{
    /// <summary>A fragment's text in this snapshot: the buffer for the open one, the disk text for the rest.</summary>
    public static string TextOf(this LanguageService.Snapshot snap, string fragment) =>
        fragment == snap.Fragment ? snap.Text : snap.DiskTexts.GetValueOrDefault(fragment) ?? "";
}
