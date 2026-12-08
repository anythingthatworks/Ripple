using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using Ripple.Core;
using Ripple.Language.Fixes;

namespace Ripple.Language;

/// <summary>What a code fix needs: the buffer, its analysis, its syntax and semantics, and the diagnostics in the range.</summary>
internal sealed class FixContext
{
    public required LanguageService Service { get; init; }
    public required LanguageService.Snapshot Snap { get; init; }
    public required ProgramAnalysis Analysis { get; init; }
    public required SyntaxNode Root { get; init; }
    public required SemanticModel Model { get; init; }
    public required LangRange Range { get; init; }
    public required TextSpan Span { get; init; }
    public required IReadOnlyList<RippleDiagnostic> Diagnostics { get; init; }

    public string Fragment => Snap.Fragment;
    public string Text => Snap.Text;
    public SourceText FragmentText => Snap.FragmentText;

    /// <summary>A fragment's current text: the buffer for the open one, the disk for others.</summary>
    public string TextOf(string fragment) => Snap.TextOf(fragment);

    public bool FragmentExists(string name) => Snap.Documents.ContainsKey(name);

    /// <summary>Fragment offset of a diagnostic's start.</summary>
    public int OffsetOf(int line, int column) => LanguageService.ToFragmentOffset(FragmentText, line, column);

    /// <summary>Edits to the open fragment, applied by the client as one undo step.</summary>
    public CodeActionResult Edit(IEnumerable<(TextSpan Span, string Text)> edits) =>
        new(edits.OrderByDescending(e => e.Span.Start)
                .Select(e => new FragmentEdit(Fragment, LanguageService.MapSpan(FragmentText, new TextSpan(e.Span.Start + LanguageService.Prefix, e.Span.Length))!, e.Text))
                .ToList(),
            [], new Dictionary<string, string>());

    /// <summary>File operations the server carries out, followed by one reload.</summary>
    public static CodeActionResult Files(IReadOnlyList<FileOp> ops, IReadOnlyDictionary<string, string>? renames = null) =>
        new([], ops, renames ?? new Dictionary<string, string>());

    /// <summary>Applies non-overlapping edits (fragment offsets) to a text.</summary>
    public static string Apply(string text, IEnumerable<(TextSpan Span, string Text)> edits)
    {
        StringBuilder sb = new StringBuilder(text);
        foreach ((TextSpan span, string? replacement) in edits.OrderByDescending(e => e.Span.Start))
        {
            sb.Remove(span.Start, span.Length);
            sb.Insert(span.Start, replacement);
        }
        return sb.ToString();
    }
}

/// <summary>A quick fix or refactoring. Each is a small class so it can be tested on its own.</summary>
internal interface ICodeFix
{
    IEnumerable<CodeActionDto> Offer(FixContext context);

    /// <summary>Applies the action with this id, or returns null if the id is not this fix's.</summary>
    Task<CodeActionResult?> ApplyAsync(FixContext context, string id, string? argument, CancellationToken ct);
}

public sealed partial class LanguageService
{
    private static readonly ICodeFix[] CodeFixes =
    [
        new PreviousFix(), new MutableTypeFix(), new FileNameFix(), new MoveDeclarationFix(), new ReservedNameFix(),
        new UnknownNameFix(), new UseChaosFix(), new SortedCollectionFix(), new ExtractHelper(),
        new NoTriggerFix(), new ReadToTriggerFix(), new EventFix(),
        new MergeReactionsFix(), new BreakLoopFix(), new ConvertToDefinitionFix(), new CombineTriggersFix(), new ExplicitTypeFix(),
    ];

    /// <summary>The quick fixes and refactorings available for a range of the open fragment (C10).</summary>
    public async Task<IReadOnlyList<CodeActionDto>> CodeActionsAsync(LangRequest request, LangRange range, CancellationToken ct = default)
    {
        FixContext context = await FixContextAsync(request, range, ct);
        return CodeFixes.SelectMany(f =>
        {
            try { return f.Offer(context).ToList(); }
            catch (Exception e) when (e is not OperationCanceledException) { return []; } // a broken fix never hides the others
        }).OrderByDescending(a => a.IsPreferred).ToList();
    }

    /// <summary>Applies one code action. <paramref name="argument"/> carries input such as a new helper's name.</summary>
    public async Task<CodeActionResult> ApplyCodeActionAsync(LangRequest request, LangRange range, string id, string? argument, CancellationToken ct = default)
    {
        FixContext context = await FixContextAsync(request, range, ct);
        foreach (ICodeFix fix in CodeFixes)
            if (await fix.ApplyAsync(context, id, argument, ct) is { } result) return result;
        return CodeActionResult.Fail($"No code action '{id}' here any more.");
    }

    private async Task<FixContext> FixContextAsync(LangRequest request, LangRange range, CancellationToken ct)
    {
        Snapshot snap = Take(request);
        ProgramAnalysis analysis = AnalyzeBuffer(request.Fragment, request.Text);
        int start = ToFragmentOffset(snap.FragmentText, range.Line, range.Column);
        int end = ToFragmentOffset(snap.FragmentText, range.EndLine, range.EndColumn);
        List<RippleDiagnostic> diagnostics = analysis.Diagnostics
            .Where(d => d.Fragment == request.Fragment && (d.Line == 0 || (d.Line <= range.EndLine && Math.Max(d.EndLine, d.Line) >= range.Line)))
            .ToList();
        return new FixContext
        {
            Service = this,
            Snap = snap,
            Analysis = analysis,
            Root = (await snap.Document.GetSyntaxRootAsync(ct))!,
            Model = (await snap.Document.GetSemanticModelAsync(ct))!,
            Range = range,
            Span = TextSpan.FromBounds(Math.Min(start, end), Math.Max(start, end)),
            Diagnostics = diagnostics,
        };
    }

    // Shared with the fixes.
    internal static string? NewNameProblem(string name, Snapshot snap, string? allow = null)
    {
        if (!IdentifierPattern().IsMatch(name)) return $"'{name}' is not a C# identifier: use letters, digits and _, not starting with a digit.";
        if (Microsoft.CodeAnalysis.CSharp.SyntaxFacts.GetKeywordKind(name) != Microsoft.CodeAnalysis.CSharp.SyntaxKind.None) return $"'{name}' is a C# keyword.";
        if (Builtins.BuiltinNames.IsReserved(name)) return $"'{name}' is reserved by Ripple (RP017); choose another name.";
        ProgramAnalysis a = snap.DiskAnalysis;
        IEnumerable<string> taken = a.Variables.Keys.Concat(a.Listeners.Keys).Concat(a.Helpers.Keys).Concat(a.DataTypes.Select(d => d.Name)).Concat(snap.Documents.Keys);
        if (taken.Any(n => string.Equals(n, name, StringComparison.OrdinalIgnoreCase) && n != allow))
            return $"'{name}' is already declared in the program (RP021); choose another name.";
        return null;
    }
}
