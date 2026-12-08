using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Ripple.Core;

namespace Ripple.Language.Fixes;

/// <summary>
/// RP008 mutable type: <b>Use ImmutableList&lt;T&gt;</b> (or ImmutableArray, ImmutableDictionary, ImmutableHashSet to
/// match). Changes the declared type, and converts a global's initializer: <c>new()</c> and <c>[]</c> become <c>[]</c>,
/// <c>new List&lt;T&gt; { a, b }</c> becomes <c>[a, b]</c>.
/// </summary>
internal sealed class MutableTypeFix : ICodeFix
{
    private const string Id = "rp008-immutable";

    private static readonly IReadOnlyDictionary<string, string> Equivalents = new Dictionary<string, string>
    {
        ["List"] = "ImmutableList", ["IList"] = "ImmutableList", ["Dictionary"] = "ImmutableDictionary",
        ["IDictionary"] = "ImmutableDictionary", ["HashSet"] = "ImmutableHashSet", ["ISet"] = "ImmutableHashSet",
        ["Queue"] = "ImmutableQueue", ["Stack"] = "ImmutableStack", ["SortedSet"] = "ImmutableSortedSet",
        ["SortedDictionary"] = "ImmutableSortedDictionary",
    };

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        if (c.Diagnostics.Any(d => d.Code == Codes.MutableType) && Plan(c) is { } plan)
            yield return new CodeActionDto(Id, $"Use {plan.NewType}", "quickfix", Codes.MutableType, true);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (id != Id) return Task.FromResult<CodeActionResult?>(null);
        return Task.FromResult<CodeActionResult?>(Plan(c) is { } plan ? c.Edit(plan.Edits) : CodeActionResult.Fail("The type is not one this fix knows how to change."));
    }

    private sealed record FixPlan(string NewType, IReadOnlyList<(TextSpan Span, string Text)> Edits);

    private static FixPlan? Plan(FixContext c)
    {
        if (RippleSymbols.TopMember(c.Root, LanguageService.Prefix) is not FieldDeclarationSyntax field) return null;
        TypeSyntax declared = field.Declaration.Type;
        // For Component<T> and Event<T> the state type is the type argument.
        TypeSyntax stateType = declared is GenericNameSyntax { Identifier.Text: "Component" or "Event", TypeArgumentList.Arguments.Count: 1 } table
            ? table.TypeArgumentList.Arguments[0]
            : declared;

        string? replacement = stateType switch
        {
            ArrayTypeSyntax array when array.RankSpecifiers.Count == 1 => $"ImmutableArray<{array.ElementType}>",
            GenericNameSyntax generic when Equivalents.TryGetValue(generic.Identifier.Text, out string? immutable) => $"{immutable}{generic.TypeArgumentList}",
            QualifiedNameSyntax { Right: GenericNameSyntax g } when Equivalents.TryGetValue(g.Identifier.Text, out string? immutable2) => $"{immutable2}{g.TypeArgumentList}",
            _ => null,
        };
        if (replacement is null) return null;

        List<(TextSpan, string)> edits = new List<(TextSpan, string)> { (Local(stateType.Span), replacement) };
        if (ReferenceEquals(stateType, declared) && field.Declaration.Variables[0].Initializer?.Value is { } value
            && Initializer(value, replacement) is { } converted)
            edits.Add((Local(value.Span), converted));
        return new FixPlan(replacement, edits);
    }

    private static TextSpan Local(TextSpan documentSpan) => new(documentSpan.Start - LanguageService.Prefix, documentSpan.Length);

    /// <summary>The initializer for the immutable type, or null to leave it as it is.</summary>
    private static string? Initializer(ExpressionSyntax value, string newType)
    {
        bool isDictionary = newType.StartsWith("ImmutableDictionary", StringComparison.Ordinal) || newType.StartsWith("ImmutableSortedDictionary", StringComparison.Ordinal);
        IReadOnlyList<ExpressionSyntax>? items = value switch
        {
            ImplicitObjectCreationExpressionSyntax creation => creation.Initializer?.Expressions.ToList() ?? [],
            ObjectCreationExpressionSyntax creation => creation.Initializer?.Expressions.ToList() ?? [],
            ArrayCreationExpressionSyntax array => array.Initializer?.Expressions.ToList() ?? [],
            ImplicitArrayCreationExpressionSyntax implicitArray => implicitArray.Initializer.Expressions.ToList(),
            InitializerExpressionSyntax init => init.Expressions.ToList(),
            CollectionExpressionSyntax => null, // [] and [a, b] already work for immutable collections
            _ => null,
        };
        if (items is null) return null;
        if (isDictionary)
        {
            // Collection expressions do not build dictionaries: an empty one, or the old one converted.
            return items.Count == 0
                ? $"{newType}.Empty"
                : $"new {newType["Immutable".Length..]} {{ {string.Join(", ", items.Select(i => i.ToString()))} }}.ToImmutableDictionary()";
        }
        return $"[{string.Join(", ", items.Select(i => i.ToString()))}]";
    }
}
