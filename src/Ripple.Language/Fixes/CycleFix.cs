using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Ripple.Core;

namespace Ripple.Language.Fixes;

/// <summary>
/// RP014 cycle: <b>Read X from the previous frame</b>. Uses the variable and listener the cycle message suggests
/// (<c>GraphOrdering.DescribeCycle</c>) and that listener's read sites of X: each read is wrapped in <c>Previous(X)</c>,
/// and a per-entity listener's <c>in</c> parameter gets <c>[Previous]</c> instead. Preferred.
/// </summary>
internal sealed partial class CycleFix : ICodeFix
{
    private const string Id = "cycle-previous";

    [GeneratedRegex(@"Previous\((\w+)\) in (\w+)")]
    private static partial Regex Suggestion();

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        if (Plan(c) is { } plan)
            yield return new CodeActionDto(Id, $"Read {plan.Variable} from the previous frame in {plan.Listener}", "quickfix", Codes.Cycle, true);
    }

    public async Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (id != Id) return null;
        await Task.CompletedTask;
        if (Plan(c) is not { } plan) return CodeActionResult.Fail("There is no cycle to break here any more.");
        var text = c.TextOf(plan.Fragment);
        if (plan.Fragment == c.Fragment) return c.Edit(plan.Edits);
        var ops = new List<FileOp> { new(FileOp.Write, plan.Fragment, FixContext.Apply(text, plan.Edits)) };
        // The open fragment's buffer is written too (as a rename does), so the reload sees what the editor shows.
        ops.Add(new FileOp(FileOp.Write, c.Fragment, c.Text));
        return FixContext.Files(ops);
    }

    private sealed record FixPlan(string Variable, string Listener, string Fragment, IReadOnlyList<(TextSpan Span, string Text)> Edits);

    private static FixPlan? Plan(FixContext c)
    {
        foreach (var diagnostic in c.Diagnostics.Where(d => d.Code == Codes.Cycle))
        {
            if (Suggestion().Match(diagnostic.Message) is not { Success: true } m) continue;
            var (variable, listenerName) = (m.Groups[1].Value, m.Groups[2].Value);
            if (!c.Analysis.Listeners.TryGetValue(listenerName, out var listener)) continue;
            var text = c.TextOf(listener.Fragment);
            var source = SourceText.From(text);
            var edits = new List<(TextSpan, string)>();

            // A per-entity listener reading the component through an 'in' parameter: mark the parameter [Previous].
            var parameter = listener.Params.FirstOrDefault(p => p.Component == variable);
            if (parameter is not null)
            {
                if (parameter.IsRef) continue; // read and written through 'ref': the previous frame cannot be written
                var declaration = listener.Syntax.ParameterList.Parameters.First(p => p.Identifier.Text == variable);
                var offset = declaration.SpanStart - LanguageService.Prefix;
                edits.Add((new TextSpan(offset, 0), "[Previous] "));
            }
            else
            {
                var sites = listener.Sites.Where(s => s.Target == variable && s.Location.Fragment == listener.Fragment).ToList();
                var writes = sites.Where(s => s.Kind == EdgeKinds.Write).Select(s => (s.Location.Line, s.Location.Column)).ToHashSet();
                foreach (var site in sites.Where(s => s.Kind == EdgeKinds.Read && !writes.Contains((s.Location.Line, s.Location.Column))))
                {
                    var offset = LanguageService.ToFragmentOffset(source, site.Location.Line, site.Location.Column);
                    if (offset + variable.Length > text.Length || text.Substring(offset, variable.Length) != variable) continue;
                    edits.Add((new TextSpan(offset, variable.Length), $"Previous({variable})"));
                }
            }
            if (edits.Count > 0) return new FixPlan(variable, listenerName, listener.Fragment, edits);
        }
        return null;
    }
}
