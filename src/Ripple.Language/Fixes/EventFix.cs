using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Ripple.Core;

namespace Ripple.Language.Fixes;

/// <summary>
/// RP032, a removed <c>Event&lt;T&gt;</c>: <b>Make X a variable that functions trigger on</b> (TRIGGERS_SPEC 7.4). The
/// declaration becomes <c>T X = default;</c>; every <c>X.Emit(v)</c> becomes <c>X = v;</c> (each write is a happening);
/// every function looping <c>foreach (var h in X)</c> gets a <c>Written&lt;T&gt; X</c> trigger and the loop becomes its
/// body, run once per write. Works on syntax across all fragments, since the old event no longer compiles. Preferred.
/// </summary>
internal sealed class EventFix : ICodeFix
{
    private const string Prefix = "rp032-event:";

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        foreach (var (name, _) in Events(c))
            yield return new CodeActionDto($"{Prefix}{name}", $"Make {name} a variable that functions trigger on for every write", "quickfix", Codes.EventRemoved, true);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal)) return Task.FromResult<CodeActionResult?>(null);
        var name = id[Prefix.Length..];
        var match = Events(c).FirstOrDefault(e => e.Name == name);
        if (match.Name is null) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail($"{name} is not an event any more."));
        var type = match.Type;

        var changes = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var fragment in c.Snap.Documents.Keys.Concat([c.Fragment]).Distinct())
        {
            var text = c.TextOf(fragment);
            if (Rewrite(text, name, type) is { } rewritten && rewritten != text) changes[fragment] = rewritten;
        }
        changes.TryAdd(c.Fragment, c.Text);
        var ops = Reactions.Store(c, changes); // a new trigger is a new key: those reactions move to their new names
        return Task.FromResult<CodeActionResult?>(FixContext.Files(ops));
    }

    /// <summary>The event fields in the open fragment's diagnostics: name and payload type.</summary>
    private static IEnumerable<(string Name, string Type)> Events(FixContext c)
    {
        foreach (var d in c.Diagnostics.Where(d => d.Code == Codes.EventRemoved && d.Line > 0))
        {
            var token = c.Root.FindToken(c.OffsetOf(d.Line, d.Column) + LanguageService.Prefix);
            if (token.Parent?.AncestorsAndSelf().OfType<FieldDeclarationSyntax>().FirstOrDefault() is not { } field) continue;
            if (field.Declaration.Type is not GenericNameSyntax { Identifier.Text: "Event", TypeArgumentList.Arguments.Count: 1 } evt) continue;
            yield return (field.Declaration.Variables[0].Identifier.Text, evt.TypeArgumentList.Arguments[0].ToString());
        }
    }

    /// <summary>One fragment's text with the event turned into a variable.</summary>
    private static string? Rewrite(string text, string name, string type)
    {
        var root = CSharpSyntaxTree.ParseText(Analyzer.WrapperPrefix + text + Analyzer.WrapperSuffix).GetRoot();
        var offset = Analyzer.WrapperPrefix.Length;
        var edits = new List<(TextSpan Span, string Text)>();
        string Indent(SyntaxNode node) => new(' ', node.GetLocation().GetLineSpan().StartLinePosition.Character);

        foreach (var field in root.DescendantNodes().OfType<FieldDeclarationSyntax>())
            if (field.Declaration.Variables.Count == 1 && field.Declaration.Variables[0].Identifier.Text == name
                && field.Declaration.Type is GenericNameSyntax { Identifier.Text: "Event" })
                edits.Add((new TextSpan(field.SpanStart - offset, field.Span.Length), $"{type} {name} = default;"));

        // X.Emit(v) → X = v
        foreach (var call in root.DescendantNodes().OfType<InvocationExpressionSyntax>())
            if (call.Expression is MemberAccessExpressionSyntax { Name.Identifier.Text: "Emit", Expression: IdentifierNameSyntax { Identifier.Text: var target } }
                && target == name && call.ArgumentList.Arguments.Count == 1)
                edits.Add((new TextSpan(call.SpanStart - offset, call.Span.Length), $"{name} = {call.ArgumentList.Arguments[0]}"));

        // void F() { ... foreach (var h in X) BODY ... } → void F(Written<T> X) { ... { var h = X.Value; BODY } ... }
        foreach (var method in root.DescendantNodes().OfType<MethodDeclarationSyntax>())
        {
            var loops = method.DescendantNodes().OfType<ForEachStatementSyntax>()
                .Where(f => f.Expression is IdentifierNameSyntax { Identifier.Text: var n } && n == name).ToList();
            if (loops.Count == 0) continue;
            var open = method.ParameterList.OpenParenToken.Span.End - offset;
            edits.Add((new TextSpan(open, 0), method.ParameterList.Parameters.Count == 0 ? $"Written<{type}> {name}" : $"Written<{type}> {name}, "));
            foreach (var loop in loops)
            {
                var indent = Indent(loop);
                var body = loop.Statement is BlockSyntax block
                    ? string.Join("\n", block.Statements.Select(s => indent + "    " + s.ToString().Replace("\n", "\n    ")))
                    : indent + "    " + loop.Statement;
                edits.Add((new TextSpan(loop.SpanStart - offset, loop.Span.Length),
                    $"{{\n{indent}    {type} {loop.Identifier.Text} = {name}.Value;\n{body}\n{indent}}}"));
            }
        }
        return edits.Count == 0 ? null : FixContext.Apply(text, edits);
    }
}
