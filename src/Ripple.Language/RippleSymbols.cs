using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Language;

/// <summary>Recognizes Ripple's kinds of symbols: program variables, listeners, helpers, types and built-ins.</summary>
internal static class RippleSymbols
{
    public static bool IsProgramClass(INamedTypeSymbol? type) =>
        type is { Name: "RippleProgram", ContainingType: null } && type.ContainingNamespace.IsGlobalNamespace;

    /// <summary>Declared in a fragment (program declarations, their members, locals and parameters).</summary>
    public static bool IsInProgram(ISymbol symbol) =>
        symbol.Locations.Any(l => l.IsInSource && l.SourceTree?.FilePath != "<prelude>.cs" && !string.IsNullOrEmpty(l.SourceTree?.FilePath));

    public static bool IsBuiltin(ISymbol symbol)
    {
        if (symbol.ContainingType?.OriginalDefinition is { Name: nameof(ProgramBase) } t && t.ContainingNamespace.ToDisplayString() == "Ripple.Builtins") return true;
        string? ns = (symbol as INamespaceOrTypeSymbol ?? symbol.ContainingType as ISymbol)?.ContainingNamespace?.ToDisplayString();
        return ns == "Ripple.Builtins" || symbol is INamespaceSymbol { Name: "Builtins" } && symbol.ContainingNamespace?.Name == "Ripple";
    }

    /// <summary>"global", "component", "event" or "builtin" for a program or built-in variable; null otherwise.</summary>
    public static string? VariableKind(ISymbol? symbol)
    {
        switch (symbol)
        {
            case IFieldSymbol { IsConst: false } field when IsProgramClass(field.ContainingType?.OriginalDefinition):
                return TableKind(field.Type) ?? "global";
            case IPropertySymbol property when IsBuiltin(property) && BuiltinNames.Variables.ContainsKey(property.Name):
                return "builtin";
            // A per-entity listener's ref/in parameter is named after the component it takes, and stands for it.
            case IParameterSymbol { RefKind: RefKind.Ref or RefKind.In, ContainingSymbol: IMethodSymbol { ReturnsVoid: true } owner } parameter
                when IsProgramClass(owner.ContainingType)
                     && owner.ContainingType.GetMembers(parameter.Name).OfType<IFieldSymbol>().Any(f => TableKind(f.Type) == "component"):
                return "component";
            // A trigger parameter is named after the variable it runs on, and stands for it.
            case IParameterSymbol { RefKind: RefKind.None, ContainingSymbol: IMethodSymbol { ReturnsVoid: true } owner } parameter
                when IsProgramClass(owner.ContainingType):
                if (owner.ContainingType.GetMembers(parameter.Name).OfType<IFieldSymbol>().FirstOrDefault(f => !f.IsConst) is { } variable)
                    return TableKind(variable.Type) ?? "global";
                return BuiltinNames.Inputs.ContainsKey(parameter.Name) ? "builtin" : null;
            default:
                return null;
        }
    }

    /// <summary>"component" or "event" for <c>Component&lt;T&gt;</c> / <c>Event&lt;T&gt;</c>.</summary>
    public static string? TableKind(ITypeSymbol type) =>
        type is INamedTypeSymbol { IsGenericType: true } named && named.ContainingNamespace?.ToDisplayString() == "Ripple.Builtins"
            ? named.Name switch { "Component" => "component", "Event" => "event", _ => null }
            : null;

    /// <summary>The value type shown for a variable: the element type of a table or event, otherwise its own type.</summary>
    public static string ValueType(ISymbol symbol)
    {
        ITypeSymbol? type = symbol switch { IFieldSymbol f => f.Type, IPropertySymbol p => p.Type, IParameterSymbol a => a.Type, _ => null };
        if (type is null) return "";
        if (TableKind(type) is not null) type = ((INamedTypeSymbol)type).TypeArguments[0];
        return type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
    }

    /// <summary>Whether a type definition could hold state: generic definitions are judged with <c>int</c> arguments.</summary>
    public static bool IsMutableForState(ITypeSymbol type, Compilation compilation)
    {
        if (type is INamedTypeSymbol { IsGenericType: true } named && named.IsDefinition)
        {
            INamedTypeSymbol arg = compilation.GetSpecialType(SpecialType.System_Int32);
            type = named.Construct(named.TypeParameters.Select(_ => (ITypeSymbol)arg).ToArray());
        }
        return !TypeRules.IsImmutable(type);
    }

    /// <summary>The fragment's top-level member (inside the analyzer's wrapper class) that contains a document position.</summary>
    public static MemberDeclarationSyntax? TopMember(SyntaxNode root, int position)
    {
        ClassDeclarationSyntax? wrapper = root.ChildNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault();
        return wrapper?.Members.FirstOrDefault(m => m.FullSpan.Contains(position) || m.FullSpan.End == position) ?? wrapper?.Members.FirstOrDefault();
    }

    public enum MethodRole { None, Listener, PerEntityListener, Helper }

    /// <summary>What a fragment's method is, judged from its syntax as the analyzer would (section 4.4 of the spec).</summary>
    public static MethodRole RoleOf(MemberDeclarationSyntax? member)
    {
        if (member is not MethodDeclarationSyntax method) return MethodRole.None;
        bool returnsVoid = method.ReturnType is PredefinedTypeSyntax p && p.Keyword.IsKind(SyntaxKind.VoidKeyword);
        if (!returnsVoid || method.TypeParameterList is not null) return MethodRole.Helper;
        List<ParameterSyntax> parameters = method.ParameterList.Parameters.ToList();
        if (parameters.Count == 0) return MethodRole.Listener;
        // A function's parameters are an Entity, components (ref/in) and triggers: by-value parameters named after a
        // variable, which are PascalCase like every variable (a helper's parameters are camelCase), or Written<T>/Changed<T>.
        static bool IsIteration(ParameterSyntax x) => x.Modifiers.Any(m => m.IsKind(SyntaxKind.RefKeyword) || m.IsKind(SyntaxKind.InKeyword));
        static bool IsTrigger(ParameterSyntax x) => x.Modifiers.Count == 0 &&
            (x.Type is GenericNameSyntax { Identifier.Text: BuiltinNames.Written or BuiltinNames.Changed } || char.IsUpper(x.Identifier.Text.FirstOrDefault()));
        static bool IsEntity(ParameterSyntax x) => x.Type?.ToString() == "Entity" && x.Modifiers.Count == 0;
        if (!parameters.All(x => IsEntity(x) || IsIteration(x) || IsTrigger(x))) return MethodRole.Helper;
        return parameters.Any(IsIteration) ? MethodRole.PerEntityListener : MethodRole.Listener;
    }

    /// <summary>The symbol a token names, or declares.</summary>
    public static ISymbol? SymbolAt(SemanticModel model, SyntaxToken token, CancellationToken ct = default)
    {
        SyntaxNode? node = token.Parent;
        while (node is not null)
        {
            SymbolInfo info = model.GetSymbolInfo(node, ct);
            ISymbol? symbol = info.Symbol ?? info.CandidateSymbols.FirstOrDefault() ?? model.GetDeclaredSymbol(node, ct);
            if (symbol is not null) return symbol;
            if (node is not (IdentifierNameSyntax or GenericNameSyntax or QualifiedNameSyntax)) break;
            node = node.Parent;
        }
        return null;
    }

    /// <summary>The identifier token at (or just before) a position.</summary>
    public static SyntaxToken IdentifierAt(SyntaxNode root, int position)
    {
        SyntaxToken token = root.FindToken(position);
        if (!token.IsKind(SyntaxKind.IdentifierToken) && position > 0)
        {
            SyntaxToken before = root.FindToken(position - 1);
            if (before.IsKind(SyntaxKind.IdentifierToken) && before.Span.End == position) token = before;
        }
        return token;
    }

    /// <summary>Whether an expression is the argument of <c>Previous(...)</c>.</summary>
    public static bool IsPreviousArgument(SyntaxNode node) =>
        node.Parent is ArgumentSyntax { Parent: ArgumentListSyntax { Parent: InvocationExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.Text: BuiltinNames.Previous } } } };
}
