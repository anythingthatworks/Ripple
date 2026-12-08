using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Ripple.Compiler;

/// <summary>
/// Wraps every helper so a replayed frame can record its calls (Ripple.Builtins.CallTrace): the arguments when it is
/// entered, every value it returns. Live play only pays a field read per call. Ref-returning helpers and iterators are left
/// as they are; lambdas and local functions inside a helper are not touched. Nothing is added on new lines, so line numbers
/// stay those of the fragment.
/// </summary>
internal sealed class CallTraceRewriter(ISet<string> helpers) : CSharpSyntaxRewriter
{
    private const string T = "global::Ripple.Builtins.CallTrace";

    public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax m)
    {
        if (!helpers.Contains(m.Identifier.Text) || m.ReturnType is RefTypeSyntax) return m;
        if (m.DescendantNodes().Any(n => n is YieldStatementSyntax)) return m;
        if (m.Body is null && m.ExpressionBody is null) return m;
        bool isVoid = m.ReturnType is PredefinedTypeSyntax p && p.Keyword.IsKind(SyntaxKind.VoidKeyword);
        IEnumerable<string> args = m.ParameterList.Parameters
            .Where(x => !x.Modifiers.Any(SyntaxKind.OutKeyword) && x.Type is not null && !x.Type.ToString().Contains("Span<"))
            .Select(x => "(object)" + x.Identifier.Text);
        StatementSyntax enter = SyntaxFactory.ParseStatement(
            $"var __ct = {T}.On ? {T}.Enter(\"{m.Identifier.Text}\", new object[] {{ {string.Join(", ", args)} }}) : -1; ");
        string returnType = m.ReturnType.WithoutTrivia().ToString();

        if (m.ExpressionBody is { } arrow)
        {
            ExpressionSyntax expr = arrow.Expression;
            BlockSyntax body = isVoid
                ? SyntaxFactory.Block(enter, SyntaxFactory.ExpressionStatement(expr), SyntaxFactory.ParseStatement($"{T}.Exit(__ct); "))
                : SyntaxFactory.Block(enter, SyntaxFactory.ReturnStatement(Wrap(expr, returnType)));
            return m.WithExpressionBody(null).WithSemicolonToken(default).WithBody(body.WithTrailingTrivia(m.SemicolonToken.TrailingTrivia));
        }

        BlockSyntax block = m.Body!;
        if (isVoid)
        {
            TryStatementSyntax guarded = SyntaxFactory.TryStatement(SyntaxFactory.Block(block.Statements),
                default, SyntaxFactory.FinallyClause(SyntaxFactory.Block(SyntaxFactory.ParseStatement($"{T}.Exit(__ct); "))));
            return m.WithBody(block.WithStatements(SyntaxFactory.List<StatementSyntax>([enter, guarded])));
        }
        BlockSyntax rewritten = (BlockSyntax)new Returns(e => Wrap(e, returnType)).Visit(block)!;
        return m.WithBody(rewritten.WithStatements(rewritten.Statements.Insert(0, enter)));
    }

    private static ExpressionSyntax Wrap(ExpressionSyntax e, string type) =>
        SyntaxFactory.ParseExpression($"{T}.Exit<{type}>(__ct, ({e.WithoutTrivia()}))").WithTriviaFrom(e);

    /// <summary>Rewrites the method's own return statements, not those of lambdas or local functions inside it.</summary>
    private sealed class Returns(Func<ExpressionSyntax, ExpressionSyntax> wrap) : CSharpSyntaxRewriter
    {
        public override SyntaxNode? VisitReturnStatement(ReturnStatementSyntax r) =>
            r.Expression is null ? r : r.WithExpression(wrap(r.Expression));

        public override SyntaxNode? VisitParenthesizedLambdaExpression(ParenthesizedLambdaExpressionSyntax n) => n;
        public override SyntaxNode? VisitSimpleLambdaExpression(SimpleLambdaExpressionSyntax n) => n;
        public override SyntaxNode? VisitAnonymousMethodExpression(AnonymousMethodExpressionSyntax n) => n;
        public override SyntaxNode? VisitLocalFunctionStatement(LocalFunctionStatementSyntax n) => n;
    }
}
