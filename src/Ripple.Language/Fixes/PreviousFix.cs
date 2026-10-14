using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Language.Fixes;

/// <summary>
/// RP031: <b>Remove the redundant Previous</b> (TRIGGERS_SPEC 3.4). Every read already sees the start of the instant, so
/// <c>Previous(X)</c> becomes <c>X</c> and a <c>[Previous]</c> parameter attribute is dropped. Preferred.
/// </summary>
internal sealed class PreviousFix : ICodeFix
{
    private const string Prefix = "rp031-previous:";

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        foreach (var (diagnostic, node) in Sites(c))
            yield return new CodeActionDto($"{Prefix}{diagnostic.Line}:{diagnostic.Column}",
                node is AttributeListSyntax ? "Remove [Previous]" : "Remove Previous(…)", "quickfix", Codes.PreviousNotNeeded, true);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal)) return Task.FromResult<CodeActionResult?>(null);
        var parts = id[Prefix.Length..].Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], out var line) || !int.TryParse(parts[1], out var column))
            return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("Malformed action."));
        var node = Sites(c).FirstOrDefault(x => x.Diagnostic.Line == line && x.Diagnostic.Column == column).Node;
        if (node is null) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("That Previous is no longer there."));
        return Task.FromResult<CodeActionResult?>(c.Edit([Edit(node)]));
    }

    private static (TextSpan, string) Edit(SyntaxNode node)
    {
        if (node is InvocationExpressionSyntax call)
            return (new TextSpan(call.SpanStart - LanguageService.Prefix, call.Span.Length), call.ArgumentList.Arguments[0].ToString());
        // The attribute list and the space after it.
        var span = node.FullSpan;
        return (new TextSpan(node.SpanStart - LanguageService.Prefix, span.End - node.SpanStart), "");
    }

    private static IEnumerable<(RippleDiagnostic Diagnostic, SyntaxNode Node)> Sites(FixContext c)
    {
        foreach (var d in c.Diagnostics.Where(d => d.Code == Codes.PreviousNotNeeded && d.Line > 0))
        {
            var token = c.Root.FindToken(c.OffsetOf(d.Line, d.Column) + LanguageService.Prefix);
            SyntaxNode? node = token.Parent?.AncestorsAndSelf().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => i.Expression is IdentifierNameSyntax { Identifier.Text: BuiltinNames.Previous } && i.ArgumentList.Arguments.Count == 1);
            if (node is null && token.Parent?.AncestorsAndSelf().OfType<ParameterSyntax>().FirstOrDefault() is { } parameter)
                node = parameter.AttributeLists.FirstOrDefault(l => l.Attributes.Count == 1 && l.Attributes[0].Name.ToString() is "Previous" or "PreviousAttribute");
            if (node is not null) yield return (d, node);
        }
    }
}
