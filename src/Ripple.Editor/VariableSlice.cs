using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Ripple.Core;

namespace Ripple.Editor;

/// <summary>
/// The code of one variable (CODE_EDITING_SPEC C15): every fragment that declares, defines or writes it, with
/// the lines that matter marked. A write keeps its statement, the headers of the statements around it (the ifs and
/// loops it sits in), the member's signature (its trigger), and the local values it is computed from, back to their
/// declarations. Everything else in the fragment is folded away by the editor.
/// </summary>
internal static class VariableSlice
{
    public sealed record Write(int Line, string Kind, string? Mark);
    public sealed record Shared(int Line, IReadOnlyList<string> Variables);
    public sealed record Section(string Fragment, string Role, IReadOnlyList<string> Owners, IReadOnlyList<int[]> Keep,
        IReadOnlyList<Write> Writes, IReadOnlyList<Shared> Shared);
    public sealed record Result(string Variable, IReadOnlyList<Section> Sections);

    public static Result? Build(ProgramAnalysis analysis, string variable)
    {
        if (!analysis.Variables.TryGetValue(variable, out VariableDecl? decl)) return null;
        List<Section> sections = new List<Section>();
        IReadOnlyList<GraphEdge> edges = analysis.Graph.Edges;

        // Writes to other variables, by fragment and line: a kept line that also writes something else is shared.
        Dictionary<(string Fragment, int Line), List<string>> otherWrites = edges.Where(e => e.To != variable && e.Kind is EdgeKinds.Write or EdgeKinds.SpawnInit)
            .SelectMany(e => e.Locations.Select(l => (l.Fragment, l.Line, e.To)))
            .GroupBy(x => (x.Fragment, x.Line))
            .ToDictionary(g => g.Key, g => g.Select(x => x.To).Distinct().Order(StringComparer.Ordinal).ToList());

        // Where it is declared (its type and starting value) and, for a definition, every part that defines it.
        DefinitionDecl? definition = analysis.Definitions.GetValueOrDefault(variable);
        HashSet<string> defined = definition?.Parts.Select(p => p.Fragment).ToHashSet() ?? [];
        if (decl.Fragment is { } home && !defined.Contains(home) && analysis.Trees.ContainsKey(home))
            sections.Add(new Section(home, "declaration", [], [[1, 1_000_000]], [], []));
        foreach (DefinitionPart part in definition?.Parts ?? [])
        {
            if (!analysis.Trees.TryGetValue(part.Fragment, out SyntaxTree? tree)) continue;
            (int Start, int End) span = Lines(tree, part.Syntax);
            sections.Add(new Section(part.Fragment, "definition", [variable], [[span.Start, span.End]], [], []));
        }

        // Every write, grouped by the fragment it is in (a reaction's own, or a helper's it calls).
        IOrderedEnumerable<IGrouping<string, (SourceLocation Location, GraphEdge Edge)>> writes = edges.Where(e => e.To == variable && e.Kind is EdgeKinds.Write or EdgeKinds.SpawnInit)
            .SelectMany(e => e.Locations.Select(l => (Location: l, Edge: e)))
            .GroupBy(x => x.Location.Fragment)
            .OrderBy(g => g.Key, StringComparer.Ordinal);
        foreach (IGrouping<string, (SourceLocation Location, GraphEdge Edge)>? group in writes)
        {
            if (!analysis.Trees.TryGetValue(group.Key, out SyntaxTree? tree)) continue;
            SortedSet<int> keep = new SortedSet<int>();
            Slicer slicer = new Slicer(tree, keep);
            foreach ((SourceLocation? location, GraphEdge _) in group) slicer.KeepWrite(location.Line);
            slicer.KeepSources();
            List<Shared> shared = keep.Where(l => otherWrites.ContainsKey((group.Key, l)))
                .Select(l => new Shared(l, otherWrites[(group.Key, l)])).ToList();
            sections.Add(new Section(group.Key, "writes",
                group.Select(x => x.Edge.From).Distinct().Order(StringComparer.Ordinal).ToList(),
                Ranges(keep),
                group.Select(x => new Write(x.Location.Line, x.Edge.Kind, x.Edge.Mark)).DistinctBy(w => w.Line).OrderBy(w => w.Line).ToList(),
                shared));
        }
        return new Result(variable, sections);
    }

    private static (int Start, int End) Lines(SyntaxTree tree, SyntaxNode node)
    {
        FileLinePositionSpan span = tree.GetMappedLineSpan(node.Span);
        return (span.StartLinePosition.Line + 1, span.EndLinePosition.Line + 1);
    }

    private static List<int[]> Ranges(SortedSet<int> lines)
    {
        List<int[]> ranges = new List<int[]>();
        foreach (int line in lines)
        {
            if (ranges.Count > 0 && ranges[^1][1] == line - 1) ranges[^1][1] = line;
            else ranges.Add([line, line]);
        }
        return ranges;
    }

    /// <summary>Collects the fragment lines (1-based) to show, by walking the syntax around each write.</summary>
    private sealed class Slicer(SyntaxTree tree, SortedSet<int> keep)
    {
        private readonly SyntaxNode _root = tree.GetRoot();
        private readonly int _offset = FragmentStart(tree);
        private readonly HashSet<SyntaxNode> _kept = [];
        private readonly HashSet<MemberDeclarationSyntax> _members = [];
        private int _lastWrite;

        private static int FragmentStart(SyntaxTree tree) =>
            tree.GetText().Lines.GetLineFromPosition(Analyzer.WrapperPrefix.Length).LineNumber;

        private int LineOf(SyntaxToken token) => tree.GetMappedLineSpan(token.Span).StartLinePosition.Line + 1;
        private int LineOf(SyntaxNode node) => LineOf(node.GetFirstToken());
        private int EndLineOf(SyntaxNode node) => LineOf(node.GetLastToken());

        private void KeepLines(int from, int to)
        {
            for (int l = from; l <= to; l++) if (l >= 1) keep.Add(l);
        }

        public void KeepWrite(int line)
        {
            _lastWrite = Math.Max(_lastWrite, line);
            TextLineCollection lines = tree.GetText().Lines;
            int index = line - 1 + _offset;
            if (index < 0 || index >= lines.Count) return;
            TextLine text = lines[index];
            SyntaxToken token = _root.FindToken(text.Start);
            while (token.Span.End <= text.Start && token != default) token = token.GetNextToken();
            if (token == default || token.SpanStart > text.End)
            {
                KeepLines(line, line);
                return;
            }
            SyntaxNode? statement = token.Parent?.AncestorsAndSelf().FirstOrDefault(n => n is StatementSyntax and not BlockSyntax);
            if (statement is null)
            {
                // Not in a body: a field initializer, an expression-bodied member. The member is the write.
                MemberDeclarationSyntax? member = token.Parent?.AncestorsAndSelf().OfType<MemberDeclarationSyntax>().FirstOrDefault();
                if (member is not null) KeepLines(LineOf(member), EndLineOf(member));
                else KeepLines(line, line);
                return;
            }
            KeepStatement(statement, compoundHeaderOnly: true, line);
        }

        /// <summary>Keeps a statement and the headers around it. A compound one (an if, a loop) that holds the write
        /// keeps only its header and the write's own line.</summary>
        private void KeepStatement(SyntaxNode statement, bool compoundHeaderOnly, int line = 0)
        {
            if (!_kept.Add(statement) && line == 0) return;
            if (compoundHeaderOnly && HasBody(statement))
            {
                KeepHeader(statement);
                KeepLines(line, line);
            }
            else KeepLines(LineOf(statement), EndLineOf(statement));

            foreach (SyntaxNode parent in statement.Ancestors())
            {
                if (parent is MemberDeclarationSyntax member)
                {
                    _members.Add(member);
                    KeepHeader(member);
                    if (member is BaseMethodDeclarationSyntax { Body: { } body }) KeepLines(LineOf(body.CloseBraceToken), LineOf(body.CloseBraceToken));
                    else if (member is BaseMethodDeclarationSyntax) KeepLines(EndLineOf(member), EndLineOf(member));
                    break;
                }
                if (parent is BlockSyntax block)
                {
                    KeepLines(LineOf(block.OpenBraceToken), LineOf(block.OpenBraceToken));
                    KeepLines(LineOf(block.CloseBraceToken), LineOf(block.CloseBraceToken));
                }
                else if (parent is ElseClauseSyntax)
                    KeepLines(LineOf(parent), LineOf(parent));
                else if (parent is SwitchSectionSyntax section)
                    foreach (SwitchLabelSyntax label in section.Labels) KeepLines(LineOf(label), EndLineOf(label));
                else if (parent is StatementSyntax)
                    KeepHeader(parent);
                else if (parent is LambdaExpressionSyntax or AnonymousMethodExpressionSyntax)
                {
                    // A statement inside a lambda: the statement holding the lambda is the context.
                    SyntaxNode? outer = parent.Ancestors().FirstOrDefault(n => n is StatementSyntax and not BlockSyntax);
                    if (outer is not null) KeepLines(LineOf(outer), LineOf(parent));
                }
            }
        }

        private static bool HasBody(SyntaxNode node) => node is IfStatementSyntax or ForStatementSyntax or ForEachStatementSyntax
            or ForEachVariableStatementSyntax or WhileStatementSyntax or DoStatementSyntax or UsingStatementSyntax
            or LockStatementSyntax or FixedStatementSyntax or SwitchStatementSyntax or TryStatementSyntax or CheckedStatementSyntax
            or UnsafeStatementSyntax or LabeledStatementSyntax;

        /// <summary>The lines from a node's start up to (and including) the token before its body.</summary>
        private void KeepHeader(SyntaxNode node)
        {
            int start = LineOf(node);
            SyntaxToken? last = node switch
            {
                SwitchStatementSyntax s => s.OpenBraceToken,
                DoStatementSyntax d => d.DoKeyword,
                TryStatementSyntax t => t.TryKeyword,
                BaseMethodDeclarationSyntax { Body: { } b } => b.OpenBraceToken,
                BaseMethodDeclarationSyntax { ExpressionBody: { } } m => m.GetLastToken(),
                _ => node.ChildNodes().FirstOrDefault(n => n is StatementSyntax) is { } body ? body.GetFirstToken().GetPreviousToken() : null,
            };
            int end = last is { } t2 && t2 != default ? LineOf(t2) : start;
            if (node is BaseMethodDeclarationSyntax { Body: null, ExpressionBody: null }) end = EndLineOf(node);
            KeepLines(start, Math.Max(start, end));
            if (node is DoStatementSyntax doStatement) KeepLines(LineOf(doStatement.WhileKeyword), EndLineOf(doStatement));
        }

        /// <summary>
        /// The backward slice inside each member: the locals the kept lines use, and every statement before the last
        /// kept line that declares or assigns one, repeated until nothing new is kept.
        /// </summary>
        public void KeepSources()
        {
            foreach (MemberDeclarationSyntax member in _members)
            {
                HashSet<string> locals = LocalNames(member);
                if (locals.Count == 0) continue;
                List<SyntaxNode> candidates = member.DescendantNodes().Where(n => n is StatementSyntax and not BlockSyntax && !HasBody(n)).ToList();
                for (bool changed = true; changed;)
                {
                    changed = false;
                    HashSet<string> used = UsedNames(member, locals);
                    int lastKept = _lastWrite;
                    foreach (SyntaxNode? statement in candidates)
                    {
                        if (_kept.Contains(statement) || LineOf(statement) > lastKept) continue;
                        if (!Assigns(statement).Any(used.Contains)) continue;
                        KeepStatement(statement, compoundHeaderOnly: false);
                        changed = true;
                    }
                    // Guards: an early return, continue or break before the write, in a block the write is in, decides
                    // whether it happens.
                    foreach (IfStatementSyntax guard in member.DescendantNodes().OfType<IfStatementSyntax>())
                    {
                        if (_kept.Contains(guard) || guard.Else is not null || LineOf(guard) > lastKept || !IsJump(guard.Statement)) continue;
                        if (guard.Parent is not BlockSyntax block || !keep.Contains(LineOf(block.CloseBraceToken))) continue;
                        KeepStatement(guard, compoundHeaderOnly: false);
                        changed = true;
                    }
                }
            }
        }

        private static HashSet<string> LocalNames(MemberDeclarationSyntax member)
        {
            HashSet<string> names = new HashSet<string>(StringComparer.Ordinal);
            foreach (SyntaxNode n in member.DescendantNodes())
            {
                switch (n)
                {
                    case VariableDeclaratorSyntax v: names.Add(v.Identifier.ValueText); break;
                    case SingleVariableDesignationSyntax d: names.Add(d.Identifier.ValueText); break;
                    case ForEachStatementSyntax f: names.Add(f.Identifier.ValueText); break;
                }
            }
            return names;
        }

        /// <summary>The local names read on the kept lines of a member.</summary>
        private HashSet<string> UsedNames(MemberDeclarationSyntax member, HashSet<string> locals)
        {
            HashSet<string> used = new HashSet<string>(StringComparer.Ordinal);
            foreach (IdentifierNameSyntax id in member.DescendantNodes().OfType<IdentifierNameSyntax>())
                if (locals.Contains(id.Identifier.ValueText) && keep.Contains(LineOf(id))) used.Add(id.Identifier.ValueText);
            return used;
        }

        private static bool IsJump(StatementSyntax s) => s is ReturnStatementSyntax or ContinueStatementSyntax or BreakStatementSyntax or ThrowStatementSyntax
            || s is BlockSyntax { Statements: [var only] } && IsJump(only);

        /// <summary>The local names a statement declares or assigns.</summary>
        private static IEnumerable<string> Assigns(SyntaxNode statement)
        {
            foreach (SyntaxNode n in statement.DescendantNodesAndSelf(d => d is not (LambdaExpressionSyntax or AnonymousMethodExpressionSyntax)))
            {
                switch (n)
                {
                    case VariableDeclaratorSyntax v: yield return v.Identifier.ValueText; break;
                    case SingleVariableDesignationSyntax d: yield return d.Identifier.ValueText; break;
                    case AssignmentExpressionSyntax { Left: TupleExpressionSyntax tuple }:
                        foreach (ArgumentSyntax argument in tuple.Arguments)
                            if (Root(argument.Expression) is { } t) yield return t;
                        break;
                    case AssignmentExpressionSyntax { Left: var left }:
                        if (Root(left) is { } a) yield return a;
                        break;
                    case PostfixUnaryExpressionSyntax { Operand: var o } when n.IsKind(SyntaxKind.PostIncrementExpression) || n.IsKind(SyntaxKind.PostDecrementExpression):
                        if (Root(o) is { } p) yield return p;
                        break;
                    case PrefixUnaryExpressionSyntax { Operand: var o2 } when n.IsKind(SyntaxKind.PreIncrementExpression) || n.IsKind(SyntaxKind.PreDecrementExpression):
                        if (Root(o2) is { } q) yield return q;
                        break;
                }
            }
        }

        /// <summary>The variable an assignment target starts from: <c>v</c> in <c>v</c>, <c>v.X</c>, <c>v[i]</c>.</summary>
        private static string? Root(ExpressionSyntax e) => e switch
        {
            IdentifierNameSyntax id => id.Identifier.ValueText,
            MemberAccessExpressionSyntax m => Root(m.Expression),
            ElementAccessExpressionSyntax el => Root(el.Expression),
            ParenthesizedExpressionSyntax p => Root(p.Expression),
            _ => null,
        };
    }
}
