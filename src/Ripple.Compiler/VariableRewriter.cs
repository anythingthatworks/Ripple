using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Compiler;

/// <summary>
/// Rewrites fragment syntax so that state lives in the host and every write reaches the runtime (TRIGGERS_SPEC 6):
/// <list type="bullet">
/// <item>a global <c>int Score = 0;</c> becomes <c>int Score { get => __g_Score.Value; set => __g_Score.Set(value); }</c>:
/// reads see the start of the instant (or the function's own write), and every assignment is a set;</item>
/// <item>in a function whose writes to a variable all add, <c>X += a</c>, <c>X -= a</c>, <c>X++</c> and <c>X--</c> (on a global,
/// <c>Screen</c> or a component entry) become additions the runtime can merge with other functions';</item>
/// <item>assigning a member of a global struct or record (<c>Pos.X = 7</c>) sets the whole value through a <c>with</c>
/// expression;</item>
/// <item><c>Previous(X)</c> becomes <c>X</c> (reads already see the start of the instant).</item>
/// </list>
/// Component fields are left as fields; the generated <c>__Bind</c> points them at host tables.
/// </summary>
internal sealed class VariableRewriter(SemanticModel model, ProgramAnalysis analysis) : CSharpSyntaxRewriter
{
    private ListenerDecl? _function;

    public override SyntaxNode? VisitFieldDeclaration(FieldDeclarationSyntax node)
    {
        var declarator = node.Declaration.Variables[0];
        if (!analysis.Variables.TryGetValue(declarator.Identifier.Text, out var variable) || variable.Kind != VariableKind.Global)
            return base.VisitFieldDeclaration(node);

        var cell = GlueGenerator.GlobalCell(variable.Name);
        var property = SyntaxFactory.ParseMemberDeclaration(
            $"{variable.FullTypeName} {variable.Name} {{ get => {cell}.Value; set => {cell}.Set(value); }}")!;
        return property.WithLeadingTrivia(node.GetLeadingTrivia()).WithTrailingTrivia(node.GetTrailingTrivia());
    }

    public override SyntaxNode? VisitMethodDeclaration(MethodDeclarationSyntax node)
    {
        _function = analysis.Listeners.GetValueOrDefault(node.Identifier.Text);
        try
        {
            return base.VisitMethodDeclaration(node);
        }
        finally
        {
            _function = null;
        }
    }

    public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        if (model.GetSymbolInfo(node).Symbol is IMethodSymbol { Name: BuiltinNames.Previous } method &&
            method.ContainingType?.Name == nameof(ProgramBase) && node.ArgumentList.Arguments.Count == 1)
        {
            var inner = (ExpressionSyntax)Visit(node.ArgumentList.Arguments[0].Expression)!;
            return SyntaxFactory.ParenthesizedExpression(inner).WithTriviaFrom(node);
        }
        return base.VisitInvocationExpression(node);
    }

    public override SyntaxNode? VisitAssignmentExpression(AssignmentExpressionSyntax node)
    {
        if (node.IsKind(SyntaxKind.AddAssignmentExpression) || node.IsKind(SyntaxKind.SubtractAssignmentExpression))
        {
            var op = node.IsKind(SyntaxKind.AddAssignmentExpression) ? "+" : "-";
            if (Addition(node.Left, (ExpressionSyntax)Visit(node.Right)!, op) is { } added) return added.WithTriviaFrom(node);
        }
        if (MemberWrite(node) is { } member) return member.WithTriviaFrom(node);
        return base.VisitAssignmentExpression(node);
    }

    public override SyntaxNode? VisitPostfixUnaryExpression(PostfixUnaryExpressionSyntax node) =>
        Increment(node, node.Operand, node.IsKind(SyntaxKind.PostIncrementExpression) ? "+" : "-", postfix: true) ?? base.VisitPostfixUnaryExpression(node);

    public override SyntaxNode? VisitPrefixUnaryExpression(PrefixUnaryExpressionSyntax node) =>
        node.IsKind(SyntaxKind.PreIncrementExpression) || node.IsKind(SyntaxKind.PreDecrementExpression)
            ? Increment(node, node.Operand, node.IsKind(SyntaxKind.PreIncrementExpression) ? "+" : "-", postfix: false) ?? base.VisitPrefixUnaryExpression(node)
            : base.VisitPrefixUnaryExpression(node);

    private SyntaxNode? Increment(ExpressionSyntax node, ExpressionSyntax operand, string op, bool postfix)
    {
        if (Addition(operand, SyntaxFactory.ParseExpression("1"), op) is not { } added)
        {
            if (MemberIncrement(operand, op) is { } member) return member.WithTriviaFrom(node);
            return null;
        }
        // A postfix increment's value is the old value: the new one, minus what was added.
        var type = TargetType(operand);
        if (postfix && node.Parent is not ExpressionStatementSyntax && type is not null)
            return SyntaxFactory.ParseExpression($"(({type})({added} {(op == "+" ? "-" : "+")} 1))").WithTriviaFrom(node);
        return added.WithTriviaFrom(node);
    }

    /// <summary>
    /// <c>X += a</c> as an addition the runtime merges, when the current function's writes to X all add: a global becomes
    /// <c>__g_X.Add(a, op)</c>, <c>Screen</c> becomes <c>__Screen.Add(a, op)</c>, a component entry <c>C[e]</c> becomes
    /// <c>C.Add(e, a, op)</c>. Null when the site stays an ordinary assignment (a set).
    /// </summary>
    private ExpressionSyntax? Addition(ExpressionSyntax target, ExpressionSyntax amount, string op)
    {
        if (_function is null) return null;
        var bare = target is ParenthesizedExpressionSyntax p ? p.Expression : target;
        switch (bare)
        {
            case IdentifierNameSyntax id when IsAdding(id.Identifier.Text) && model.GetSymbolInfo(id).Symbol is { } symbol:
            {
                var type = TargetType(bare);
                if (type is null) return null;
                if (symbol is IFieldSymbol field && analysis.Variables.TryGetValue(field.Name, out var v) && v.Kind == VariableKind.Global)
                    return SyntaxFactory.ParseExpression($"{GlueGenerator.GlobalCell(v.Name)}.Add({amount}, (__v, __d) => ({type})(__v {op} __d))");
                if (symbol is IPropertySymbol { Name: BuiltinNames.Screen } property && property.ContainingType?.Name == nameof(ProgramBase))
                    return SyntaxFactory.ParseExpression($"__Screen.Add({amount}, (__v, __d) => ({type})(__v {op} __d))");
                return null;
            }
            case ElementAccessExpressionSyntax { Expression: IdentifierNameSyntax table } access
                when access.ArgumentList.Arguments.Count == 1 && IsAdding(table.Identifier.Text) &&
                     model.GetSymbolInfo(table).Symbol is IFieldSymbol field2 &&
                     analysis.Variables.TryGetValue(field2.Name, out var c) && c.Kind == VariableKind.Component:
            {
                var entity = (ExpressionSyntax)Visit(access.ArgumentList.Arguments[0].Expression)!;
                return SyntaxFactory.ParseExpression($"{table.Identifier.Text}.Add({entity}, {amount}, (__v, __d) => ({c.FullTypeName})(__v {op} __d))");
            }
            default:
                return null;
        }
    }

    private bool IsAdding(string variable) => _function is not null && _function.KindOfWrite(variable) == WriteKind.Add && _function.Writes.Contains(variable)
                                              && !_function.SpawnInitWrites.Contains(variable);

    private string? TargetType(ExpressionSyntax target) =>
        model.GetTypeInfo(target).Type?.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat);

    /// <summary>
    /// <c>Pos.X = e</c> (and <c>Pos.X op= e</c>) on a global, which a property cannot assign in place, as
    /// <c>Pos = Pos with { X = e }</c>: a set of the whole value. Nested members nest the <c>with</c>.
    /// </summary>
    private ExpressionSyntax? MemberWrite(AssignmentExpressionSyntax node)
    {
        if (node.Left is not MemberAccessExpressionSyntax member || RootGlobal(member) is not { } root) return null;
        var value = (ExpressionSyntax)Visit(node.Right)!;
        if (!node.IsKind(SyntaxKind.SimpleAssignmentExpression))
        {
            var op = node.OperatorToken.Text[..^1]; // "+=" → "+"
            value = SyntaxFactory.ParseExpression($"({member}) {op} ({value})");
        }
        return SyntaxFactory.ParseExpression($"{root} = {With(member, value)}");
    }

    private ExpressionSyntax? MemberIncrement(ExpressionSyntax operand, string op)
    {
        if (operand is not MemberAccessExpressionSyntax member || RootGlobal(member) is not { } root) return null;
        return SyntaxFactory.ParseExpression($"{root} = {With(member, SyntaxFactory.ParseExpression($"({member}) {op} 1"))}");
    }

    /// <summary>The global at the root of a member chain (<c>Pos</c> in <c>Pos.A.X</c>), when it is a program global of struct or record type.</summary>
    private string? RootGlobal(MemberAccessExpressionSyntax member)
    {
        ExpressionSyntax cur = member;
        while (cur is MemberAccessExpressionSyntax m) cur = m.Expression;
        if (cur is not IdentifierNameSyntax id) return null;
        if (model.GetSymbolInfo(id).Symbol is not IFieldSymbol field || !analysis.Variables.TryGetValue(field.Name, out var v) || v.Kind != VariableKind.Global)
            return null;
        return id.Identifier.Text;
    }

    /// <summary><c>Pos.A.X</c> set to v: <c>Pos with { A = Pos.A with { X = v } }</c>.</summary>
    private static string With(MemberAccessExpressionSyntax member, ExpressionSyntax value)
    {
        var inner = $"{member.Expression} with {{ {member.Name} = {value} }}";
        return member.Expression is MemberAccessExpressionSyntax outer
            ? With(outer, SyntaxFactory.ParseExpression(inner))
            : inner;
    }
}
