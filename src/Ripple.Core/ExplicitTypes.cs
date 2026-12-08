using System.Collections.Immutable;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Ripple.Core;

/// <summary>
/// Every <c>var</c> in a piece of code, with the type to write instead (RP047: Ripple code names its types). Covers
/// local declarations (<c>var x = …</c>, <c>using var</c>), <c>foreach (var x in …)</c>, <c>out var x</c> and
/// deconstruction (<c>var (a, b) = …</c>, <c>foreach (var (a, b) in …)</c>, which become <c>(A a, B b)</c>). A
/// <c>var</c> pattern (<c>x is var y</c>) is left alone: naming its type would add a null check.
/// </summary>
public static class ExplicitTypes
{
    /// <param name="Span">What to replace, in the tree's coordinates.</param>
    /// <param name="Replacement">The text to write there; null when the type can't be named (an anonymous type).</param>
    /// <param name="Keyword">The <c>var</c> keyword itself, for reporting.</param>
    public sealed record Site(TextSpan Span, string? Replacement, TextSpan Keyword);

    public static IEnumerable<Site> Find(SyntaxNode root, SemanticModel model)
    {
        foreach (SyntaxNode node in root.DescendantNodes())
        {
            switch (node)
            {
                case VariableDeclarationSyntax { Type: { IsVar: true } type } declaration when declaration.Parent is LocalDeclarationStatementSyntax or UsingStatementSyntax or ForStatementSyntax:
                    yield return new Site(type.Span, Name(model.GetTypeInfo(type).Type, model, type.SpanStart), type.Span);
                    break;
                case VariableDeclarationSyntax { Type: RefTypeSyntax { Type: { IsVar: true } refType } } declaration when declaration.Parent is LocalDeclarationStatementSyntax or ForStatementSyntax:
                    yield return new Site(refType.Span, Name(model.GetTypeInfo(refType).Type, model, refType.SpanStart), refType.Span);
                    break;
                case ForEachStatementSyntax { Type: RefTypeSyntax { Type: { IsVar: true } refType } }:
                    yield return new Site(refType.Span, Name(model.GetTypeInfo(refType).Type, model, refType.SpanStart), refType.Span);
                    break;
                case ForEachStatementSyntax { Type: { IsVar: true } type }:
                    yield return new Site(type.Span, Name(model.GetTypeInfo(type).Type, model, type.SpanStart), type.Span);
                    break;
                case DeclarationExpressionSyntax { Type: { IsVar: true } type } declaration:
                    string? text = declaration.Designation switch
                    {
                        SingleVariableDesignationSyntax single => Local(model, single) is { } t ? $"{t} {single.Identifier.Text}" : null,
                        DiscardDesignationSyntax => Name(model.GetTypeInfo(declaration).Type, model, declaration.SpanStart) is { } d ? $"{d} _" : null,
                        ParenthesizedVariableDesignationSyntax tuple => Tuple(model, tuple, model.GetTypeInfo(declaration).Type),
                        _ => null,
                    };
                    yield return new Site(declaration.Span, text, type.Span);
                    break;
            }
        }
    }

    /// <summary>Applies the nameable sites to a text whose offsets are the tree's minus <paramref name="offset"/>.</summary>
    public static string Apply(string text, IEnumerable<Site> sites, int offset = 0)
    {
        StringBuilder builder = new System.Text.StringBuilder(text);
        foreach (Site? site in sites.Where(s => s.Replacement is not null).OrderByDescending(s => s.Span.Start))
        {
            int start = site.Span.Start - offset;
            if (start < 0 || start + site.Span.Length > builder.Length) continue;
            builder.Remove(start, site.Span.Length).Insert(start, site.Replacement);
        }
        return builder.ToString();
    }

    private static string? Local(SemanticModel model, SingleVariableDesignationSyntax designation) =>
        model.GetDeclaredSymbol(designation) is ILocalSymbol local ? Name(local.Type, model, designation.SpanStart) : null;

    private static string? Tuple(SemanticModel model, ParenthesizedVariableDesignationSyntax tuple, ITypeSymbol? type)
    {
        ImmutableArray<IFieldSymbol> elements = type is INamedTypeSymbol { IsTupleType: true } named ? named.TupleElements : default;
        List<string> parts = new List<string>();
        for (int i = 0; i < tuple.Variables.Count; i++)
        {
            VariableDesignationSyntax variable = tuple.Variables[i];
            ITypeSymbol? element = !elements.IsDefault && i < elements.Length ? elements[i].Type : null;
            string? part = variable switch
            {
                SingleVariableDesignationSyntax single => Local(model, single) is { } t ? $"{t} {single.Identifier.Text}" : null,
                ParenthesizedVariableDesignationSyntax nested => Tuple(model, nested, element),
                DiscardDesignationSyntax => Name(element, model, variable.SpanStart) is { } d ? $"{d} _" : null,
                _ => null,
            };
            if (part is null) return null;
            parts.Add(part);
        }
        return $"({string.Join(", ", parts)})";
    }

    private static readonly SymbolDisplayFormat Format = SymbolDisplayFormat.MinimallyQualifiedFormat
        .AddMiscellaneousOptions(SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier);

    private static string? Name(ITypeSymbol? type, SemanticModel model, int position)
    {
        if (type is null || type.TypeKind == TypeKind.Error || Unnameable(type)) return null;
        return type.ToMinimalDisplayString(model, position, Format);
    }

    private static bool Unnameable(ITypeSymbol type) => type switch
    {
        { IsAnonymousType: true } => true,
        INamedTypeSymbol named => named.TypeArguments.Any(Unnameable) || (named.IsTupleType && named.TupleElements.Any(e => Unnameable(e.Type))),
        IArrayTypeSymbol array => Unnameable(array.ElementType),
        _ => false,
    };
}
