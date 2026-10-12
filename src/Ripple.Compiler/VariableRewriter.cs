using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Compiler;

/// <summary>
/// Rewrites fragment syntax so that state lives in the host:
/// <list type="bullet">
/// <item>a global <c>int Score = 0;</c> becomes <c>ref int Score => ref __g_Score.Value;</c>, so every
/// access (assignment, <c>++</c>, <c>ref</c> arguments, struct member writes) goes through a host-owned box;</item>
/// <item><c>Previous(X)</c> becomes <c>__prev_X</c>, a generated accessor over the previous-frame snapshot.</item>
/// </list>
/// Component and event fields are left as fields; the generated <c>__Bind</c> points them at host tables.
/// </summary>
internal sealed class VariableRewriter(SemanticModel model, ProgramAnalysis analysis) : CSharpSyntaxRewriter
{
    public override SyntaxNode? VisitFieldDeclaration(FieldDeclarationSyntax node)
    {
        var declarator = node.Declaration.Variables[0];
        if (!analysis.Variables.TryGetValue(declarator.Identifier.Text, out var variable) || variable.Kind != VariableKind.Global)
            return base.VisitFieldDeclaration(node);

        var property = SyntaxFactory.ParseMemberDeclaration(
            $"ref {variable.FullTypeName} {variable.Name} => ref {GlueGenerator.GlobalBox(variable.Name)}.Value;")!;
        return property.WithLeadingTrivia(node.GetLeadingTrivia()).WithTrailingTrivia(node.GetTrailingTrivia());
    }

    public override SyntaxNode? VisitInvocationExpression(InvocationExpressionSyntax node)
    {
        if (model.GetSymbolInfo(node).Symbol is IMethodSymbol { Name: BuiltinNames.Previous } method &&
            method.ContainingType?.Name == nameof(ProgramBase) &&
            node.ArgumentList.Arguments.Count == 1 &&
            model.GetSymbolInfo(node.ArgumentList.Arguments[0].Expression).Symbol is IFieldSymbol field &&
            analysis.Variables.ContainsKey(field.Name))
        {
            return SyntaxFactory.ParenthesizedExpression(SyntaxFactory.IdentifierName(GlueGenerator.PreviousName(field.Name)))
                .WithTriviaFrom(node);
        }
        return base.VisitInvocationExpression(node);
    }
}
