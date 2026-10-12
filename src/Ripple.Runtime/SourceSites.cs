using System.Collections.Concurrent;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ripple.Core;

namespace Ripple.Runtime;

/// <summary>Source lines behind a listener's writes, for replays and why chains (HISTORY_SPEC H5, H6).</summary>
public static class SourceSites
{
    private static readonly ConditionalWeakTableCache Cache = new();

    /// <summary>
    /// The lines in a per-entity listener's body that assign its <c>ref</c> parameter for a component (<c>Position += …</c>,
    /// <c>Velocity.X = …</c>, <c>Count++</c>). The analyzer's write site for a parameter is its declaration; these are where
    /// the value actually changes. Empty when the body never assigns it.
    /// </summary>
    public static IReadOnlyList<SourceLocation> ParameterWrites(ListenerDecl listener, string component) =>
        Cache.Get(listener, component, () =>
        {
            var tree = listener.Syntax.SyntaxTree;
            var text = tree.GetText();
            var sites = new List<SourceLocation>();
            foreach (var node in listener.Syntax.DescendantNodes())
            {
                var target = node switch
                {
                    AssignmentExpressionSyntax a => a.Left,
                    PostfixUnaryExpressionSyntax p => p.Operand,
                    PrefixUnaryExpressionSyntax p when p.OperatorToken.Text is "++" or "--" => p.Operand,
                    _ => null,
                };
                if (target is null || Root(target) != component) continue;
                var mapped = node.GetLocation().GetMappedLineSpan().StartLinePosition;
                var raw = node.GetLocation().GetLineSpan().StartLinePosition.Line;
                sites.Add(new SourceLocation(listener.Fragment, mapped.Line + 1, mapped.Character + 1, text.Lines[raw].ToString().Trim()));
            }
            return sites.DistinctBy(s => s.Line).ToList();
        });

    /// <summary>Every write line of a listener for a variable: assignments of a ref parameter, else the analyzer's sites.</summary>
    public static IReadOnlyList<SourceLocation> Writes(ListenerDecl listener, string variable)
    {
        if (listener.Params.Any(p => p.Component == variable && p.IsRef) && ParameterWrites(listener, variable) is { Count: > 0 } body) return body;
        return listener.Sites.Where(s => s.Target == variable && s.Kind == EdgeKinds.Write).Select(s => s.Location).DistinctBy(s => (s.Fragment, s.Line)).ToList();
    }

    private static string? Root(ExpressionSyntax expression) => expression switch
    {
        IdentifierNameSyntax id => id.Identifier.Text,
        MemberAccessExpressionSyntax member => Root(member.Expression),
        ParenthesizedExpressionSyntax p => Root(p.Expression),
        _ => null,
    };

    /// <summary>Results per listener declaration (one per compiled analysis), dropped with it.</summary>
    private sealed class ConditionalWeakTableCache
    {
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<ListenerDecl, ConcurrentDictionary<string, IReadOnlyList<SourceLocation>>> _table = new();

        public IReadOnlyList<SourceLocation> Get(ListenerDecl listener, string key, Func<IReadOnlyList<SourceLocation>> make) =>
            _table.GetOrCreateValue(listener).GetOrAdd(key, _ => make());
    }
}
