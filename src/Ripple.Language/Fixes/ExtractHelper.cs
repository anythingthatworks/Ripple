using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Operations;
using Microsoft.CodeAnalysis.Text;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Language.Fixes;

/// <summary>
/// <b>Extract helper</b> (a refactoring on a selected expression in a listener or helper). The expression becomes a new
/// pure helper fragment. Helpers cannot read state (RP011), so every program variable it reads becomes a parameter, as
/// does every local and parameter it uses; <c>Position[e]</c> and <c>Previous(X)</c> are passed as values. The selection
/// is replaced by a call. Offered only when the extracted program analyzes without new diagnostics.
/// </summary>
internal sealed class ExtractHelper : ICodeFix
{
    private const string Id = "extract-helper";
    private const string Placeholder = "ExtractedHelper";

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        if (c.Span.IsEmpty || Plan(c, PlaceholderName(c)) is not { } plan) yield break;
        if (!AnalyzesCleanly(c, plan)) yield break;
        yield return new CodeActionDto(Id, "Extract helper…", "refactor.extract", null, false);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (id != Id) return Task.FromResult<CodeActionResult?>(null);
        string name = argument?.Trim() ?? "";
        if (LanguageService.NewNameProblem(name, c.Snap) is { } problem) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail(problem));
        if (Plan(c, name) is not { } plan) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("Select a whole expression inside a listener or helper."));
        if (!AnalyzesCleanly(c, plan)) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("The extracted helper would not analyze cleanly."));
        return Task.FromResult<CodeActionResult?>(FixContext.Files([
            new FileOp(FileOp.Write, c.Fragment, plan.NewText),
            new FileOp(FileOp.Write, name, plan.Helper),
        ]));
    }

    internal sealed record ExtractPlan(string Name, string Helper, string NewText, IReadOnlyList<string> Parameters);

    private static string PlaceholderName(FixContext c)
    {
        string name = Placeholder;
        for (int i = 2; c.FragmentExists(name) || c.Analysis.Helpers.ContainsKey(name); i++) name = Placeholder + i;
        return name;
    }

    internal static ExtractPlan? Plan(FixContext c, string name)
    {
        string text = c.Text;
        int start = c.Span.Start;
        int end = c.Span.End;
        while (start < end && char.IsWhiteSpace(text[start])) start++;
        while (end > start && char.IsWhiteSpace(text[end - 1])) end--;
        if (start >= end) return null;
        TextSpan span = new TextSpan(start + LanguageService.Prefix, end - start);

        // The selection must be exactly one expression, inside a listener or helper body, and not something written to.
        SyntaxNode node = c.Root.FindNode(span, getInnermostNodeForTie: true);
        ExpressionSyntax? expression = node.AncestorsAndSelf().OfType<ExpressionSyntax>().FirstOrDefault(e => e.Span == span);
        if (expression is null || expression is AssignmentExpressionSyntax or InitializerExpressionSyntax) return null;
        if (expression.Parent is AssignmentExpressionSyntax assignment && assignment.Left == expression) return null;
        if (expression.Parent is ArgumentSyntax { RefKindKeyword.RawKind: not 0 }) return null;
        if (expression.FirstAncestorOrSelf<MethodDeclarationSyntax>() is not { Body: not null } and not { ExpressionBody: not null }) return null;

        SemanticModel model = c.Model;
        ITypeSymbol? type = model.GetTypeInfo(expression).ConvertedType ?? model.GetTypeInfo(expression).Type;
        if (type is null or IErrorTypeSymbol || type.SpecialType == SpecialType.System_Void) return null;
        if (model.GetOperation(expression) is not { } operation) return null;

        // Side effects cannot move into a pure helper.
        foreach (IOperation op in operation.DescendantsAndSelf())
        {
            if (op is IAssignmentOperation or IIncrementOrDecrementOperation or IDeclarationExpressionOperation) return null;
            if (op is IInvocationOperation builtin && RippleSymbols.IsBuiltin(builtin.TargetMethod)
                && (BuiltinNames.EntityFunctions.Contains(builtin.TargetMethod.Name) || BuiltinNames.DrawingFunctions.Contains(builtin.TargetMethod.Name)))
                return null;
            if (op is IInvocationOperation emit && emit.TargetMethod.Name == "Emit" && emit.TargetMethod.ContainingType?.Name == "Event") return null;
        }

        // What becomes a parameter, outermost first: Previous(X), table[i], program and built-in variables, locals and parameters.
        List<(TextSpan Span, string Argument, string Name, ITypeSymbol Type)> units = new List<(TextSpan Span, string Argument, string Name, ITypeSymbol Type)>();
        Dictionary<string, string> names = new Dictionary<string, string>(StringComparer.Ordinal); // argument text → parameter name
        bool Covered(TextSpan s) => units.Any(u => u.Span.Contains(s));
        string NameFor(string argument, string baseName)
        {
            if (names.TryGetValue(argument, out string? existing)) return existing;
            string candidate = Camel(baseName);
            for (int i = 2; names.ContainsValue(candidate) || SyntaxFacts.GetKeywordKind(candidate) != SyntaxKind.None; i++) candidate = Camel(baseName) + i;
            names[argument] = candidate;
            return candidate;
        }

        foreach (IOperation op in operation.DescendantsAndSelf())
        {
            if (Covered(op.Syntax.Span)) continue;
            switch (op)
            {
                case IInvocationOperation { TargetMethod.Name: BuiltinNames.Previous } previous when RippleSymbols.IsBuiltin(previous.TargetMethod)
                                                                                                   && previous.Arguments.FirstOrDefault()?.Value is IFieldReferenceOperation prevField:
                    units.Add((op.Syntax.Span, op.Syntax.ToString(), NameFor(op.Syntax.ToString(), "previous" + prevField.Field.Name), op.Type!));
                    break;
                case IPropertyReferenceOperation { Property.IsIndexer: true, Instance: IFieldReferenceOperation table } index
                    when RippleSymbols.TableKind(table.Field.Type) == "component":
                    units.Add((op.Syntax.Span, op.Syntax.ToString(), NameFor(op.Syntax.ToString(), table.Field.Name), index.Type!));
                    break;
                case IFieldReferenceOperation field when RippleSymbols.VariableKind(field.Field) is { } kind:
                    if (kind != "global") return null; // a whole table or event cannot be passed into a helper
                    units.Add((op.Syntax.Span, field.Field.Name, NameFor(field.Field.Name, field.Field.Name), field.Type!));
                    break;
                case IPropertyReferenceOperation property when RippleSymbols.VariableKind(property.Property) == "builtin":
                    units.Add((op.Syntax.Span, property.Property.Name, NameFor(property.Property.Name, property.Property.Name), property.Type!));
                    break;
                case ILocalReferenceOperation local:
                    units.Add((op.Syntax.Span, local.Local.Name, NameFor(local.Local.Name, local.Local.Name), local.Type!));
                    break;
                case IParameterReferenceOperation parameter:
                    units.Add((op.Syntax.Span, parameter.Parameter.Name, NameFor(parameter.Parameter.Name, parameter.Parameter.Name), parameter.Type!));
                    break;
            }
        }

        string body = expression.ToString();
        int offset = expression.SpanStart;
        foreach ((TextSpan Span, string Argument, string Name, ITypeSymbol Type) unit in units.OrderByDescending(u => u.Span.Start))
            body = body[..(unit.Span.Start - offset)] + names[unit.Argument] + body[(unit.Span.End - offset)..];

        List<(string Declaration, string Argument)> parameters = units.DistinctBy(u => u.Argument)
            .Select(u => (Declaration: $"{Display(u.Type)} {names[u.Argument]}", u.Argument))
            .ToList();
        string helper = $"{Display(type)} {name}({string.Join(", ", parameters.Select(p => p.Declaration))}) => {body};\n";
        string call = $"{name}({string.Join(", ", parameters.Select(p => p.Argument))})";
        string newText = FixContext.Apply(text, [(new TextSpan(start, end - start), call)]);
        return new ExtractPlan(name, helper, newText, parameters.Select(p => p.Declaration).ToList());
    }

    private static bool AnalyzesCleanly(FixContext c, ExtractPlan plan)
    {
        static HashSet<(string?, string, string)> Keys(ProgramAnalysis a) =>
            a.Diagnostics.Select(d => (d.Fragment, d.Code, d.Message)).ToHashSet();
        HashSet<(string?, string, string)> before = Keys(c.Analysis);
        ProgramAnalysis after = LanguageService.AnalyzeWith(c.Service.DiskTexts, new Dictionary<string, string?>
        {
            [c.Fragment] = plan.NewText,
            [plan.Name] = plan.Helper,
        });
        return Keys(after).All(before.Contains);
    }

    private static string Display(ITypeSymbol type) => type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);

    private static string Camel(string name) => name.Length == 0 ? name : char.ToLowerInvariant(name[0]) + name[1..];
}
