using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Ripple.Core;

namespace Ripple.Language.Fixes;

/// <summary>
/// RP024 unstable order: <b>Use ImmutableSortedSet</b> (or ImmutableSortedDictionary). Renames the collection type where
/// the iterated value is declared: in the open fragment for a local, or in the global's own fragment (written to disk, with
/// the open buffer, and reloaded) for a program variable. <c>ToImmutableHashSet</c> and <c>ToImmutableDictionary</c> become
/// their sorted counterparts there too. Offered only when the elements are comparable without a custom comparer.
/// </summary>
internal sealed class SortedCollectionFix : ICodeFix
{
    private const string Id = "rp024-sorted";

    private static readonly IReadOnlyDictionary<string, string> SetNames = new Dictionary<string, string>
    {
        ["ImmutableHashSet"] = "ImmutableSortedSet", ["ToImmutableHashSet"] = "ToImmutableSortedSet",
    };

    private static readonly IReadOnlyDictionary<string, string> DictionaryNames = new Dictionary<string, string>
    {
        ["ImmutableDictionary"] = "ImmutableSortedDictionary", ["ToImmutableDictionary"] = "ToImmutableSortedDictionary",
    };

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        if (Plan(c) is { } plan)
            yield return new CodeActionDto(Id, $"Use {plan.Sorted}", "quickfix", Codes.UnstableOrder, true);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (id != Id) return Task.FromResult<CodeActionResult?>(null);
        if (Plan(c) is not { } plan) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("There is no hash-ordered iteration to fix here any more."));
        if (plan.Fragment == c.Fragment) return Task.FromResult<CodeActionResult?>(c.Edit(plan.Edits));
        List<FileOp> ops = new List<FileOp>
        {
            new(FileOp.Write, plan.Fragment, FixContext.Apply(c.TextOf(plan.Fragment), plan.Edits)),
            new(FileOp.Write, c.Fragment, c.Text), // the open buffer goes with it, so the reload sees what the editor shows
        };
        return Task.FromResult<CodeActionResult?>(FixContext.Files(ops));
    }

    private sealed record FixPlan(string Sorted, string Fragment, IReadOnlyList<(TextSpan Span, string Text)> Edits);

    private static FixPlan? Plan(FixContext c)
    {
        foreach (RippleDiagnostic? d in c.Diagnostics.Where(d => d.Code == Codes.UnstableOrder && d.Line > 0))
        {
            SyntaxToken token = c.Root.FindToken(c.OffsetOf(d.Line, d.Column) + LanguageService.Prefix);
            ExpressionSyntax? source = token.Parent?.AncestorsAndSelf().OfType<ExpressionSyntax>().LastOrDefault(e => e.SpanStart == token.SpanStart);
            if (source is null || HashOrder.Iterated(HashOrder.Describe(c.Model, source)) is not { } iteration) continue;
            if (!HashOrder.IsComparable(iteration.Key)) continue;
            IReadOnlyDictionary<string, string> names = iteration.Collection == "ImmutableHashSet" ? SetNames : DictionaryNames;

            // Where the iterated value is declared: a local or parameter in this fragment, or a global in its own fragment.
            ExpressionSyntax root = source is MemberAccessExpressionSyntax { Name.Identifier.Text: "Keys" or "Values" } access ? access.Expression : source;
            ISymbol? symbol = c.Model.GetSymbolInfo(root).Symbol;
            if (symbol is IFieldSymbol field && c.Analysis.Variables.TryGetValue(field.Name, out VariableDecl? variable) && variable.Fragment is { } fragment)
            {
                string text = c.TextOf(fragment);
                SyntaxTree tree = CSharpSyntaxTree.ParseText(text);
                return new FixPlan(iteration.Sorted, fragment, Renames(tree.GetRoot(), names, 0));
            }
            SyntaxNode scope = symbol is ILocalSymbol or IParameterSymbol
                ? source.Ancestors().OfType<MemberDeclarationSyntax>().LastOrDefault(m => m.Parent is ClassDeclarationSyntax) ?? (SyntaxNode)c.Root
                : c.Root;
            return new FixPlan(iteration.Sorted, c.Fragment, Renames(scope, names, LanguageService.Prefix));
        }
        return null;
    }

    private static List<(TextSpan, string)> Renames(SyntaxNode scope, IReadOnlyDictionary<string, string> names, int prefix) =>
        scope.DescendantTokens()
            .Where(t => t.IsKind(SyntaxKind.IdentifierToken) && names.ContainsKey(t.Text))
            .Select(t => (new TextSpan(t.SpanStart - prefix, t.Span.Length), names[t.Text]))
            .ToList();
}
