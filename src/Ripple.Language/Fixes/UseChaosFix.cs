using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Language.Fixes;

/// <summary>
/// RP023 randomness: <b>Use Chaos</b>. Rewrites <c>RandomFloat()</c> to <c>Chaos(keys)</c> and <c>RandomRange(a, b)</c> to
/// <c>ChaosRange(a, b, keys)</c>. The keys come from the game's own logic in scope: the enclosing loop variables, the fields
/// of the value that triggered the run, and integer or enum globals the listener already reads; then a salt unique to the call
/// site, so two calls with the same keys still differ. An <c>Entity</c> is never proposed (ids shift when anything spawns);
/// with nothing suitable in scope the keys are <c>FrameCount</c> and the salt. Preferred.
/// </summary>
internal sealed class UseChaosFix : ICodeFix
{
    private const string Prefix = "rp023-chaos:";
    private const int MaxContextKeys = 3;

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        foreach ((RippleDiagnostic? diagnostic, InvocationExpressionSyntax? call) in Calls(c))
            if (Plan(c, call) is { } plan)
                yield return new CodeActionDto($"{Prefix}{diagnostic.Line}:{diagnostic.Column}", $"Use {plan.Preview}", "quickfix", Codes.Randomness, true);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal)) return Task.FromResult<CodeActionResult?>(null);
        string[] parts = id[Prefix.Length..].Split(':');
        if (parts.Length != 2 || !int.TryParse(parts[0], out int line) || !int.TryParse(parts[1], out int column))
            return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("Malformed action."));
        InvocationExpressionSyntax? call = Calls(c).FirstOrDefault(x => x.Diagnostic.Line == line && x.Diagnostic.Column == column).Call;
        if (call is null || Plan(c, call) is not { } plan)
            return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("That random call is no longer there."));
        return Task.FromResult<CodeActionResult?>(c.Edit([(new TextSpan(call.SpanStart - LanguageService.Prefix, call.Span.Length), plan.Replacement)]));
    }

    private sealed record FixPlan(string Replacement, string Preview);

    private static IEnumerable<(RippleDiagnostic Diagnostic, InvocationExpressionSyntax Call)> Calls(FixContext c)
    {
        foreach (RippleDiagnostic? d in c.Diagnostics.Where(d => d.Code == Codes.Randomness && d.Line > 0))
        {
            SyntaxToken token = c.Root.FindToken(c.OffsetOf(d.Line, d.Column) + LanguageService.Prefix);
            InvocationExpressionSyntax? call = token.Parent?.AncestorsAndSelf().OfType<InvocationExpressionSyntax>()
                .FirstOrDefault(i => RandomName(i) is not null);
            if (call is not null) yield return (d, call);
        }
    }

    private static string? RandomName(InvocationExpressionSyntax call) =>
        call.Expression is IdentifierNameSyntax { Identifier.Text: var name } && BuiltinNames.RandomFunctions.Contains(name) ? name : null;

    private static FixPlan? Plan(FixContext c, InvocationExpressionSyntax call)
    {
        string? name = RandomName(call);
        if (name is null) return null;
        List<string> keys = ContextKeys(c, call).Take(MaxContextKeys).ToList();
        if (keys.Count == 0) keys.Add("FrameCount");
        keys.Add(Salt(call).ToString());
        string keyList = string.Join(", ", keys);
        if (name == "RandomRange")
        {
            SeparatedSyntaxList<ArgumentSyntax> args = call.ArgumentList.Arguments;
            if (args.Count != 2) return null;
            return new FixPlan($"ChaosRange({args[0]}, {args[1]}, {keyList})", $"ChaosRange(…, {keyList})");
        }
        return new FixPlan($"Chaos({keyList})", $"Chaos({keyList})");
    }

    /// <summary>1 for the first chaos or random call in the fragment, 2 for the next, and so on (document order).</summary>
    private static int Salt(InvocationExpressionSyntax call)
    {
        MemberDeclarationSyntax? member = call.Ancestors().OfType<MemberDeclarationSyntax>().LastOrDefault(m => m.Parent is ClassDeclarationSyntax);
        IEnumerable<InvocationExpressionSyntax> calls = (member ?? call.SyntaxTree.GetRoot()).DescendantNodes().OfType<InvocationExpressionSyntax>()
            .Where(i => i.Expression is IdentifierNameSyntax { Identifier.Text: var n } &&
                        (BuiltinNames.RandomFunctions.Contains(n) || BuiltinNames.ChaosFunctions.Contains(n)));
        return calls.TakeWhile(i => i.SpanStart < call.SpanStart).Count() + 1;
    }

    /// <summary>Keys from the game's logic, innermost first: loop variables, event payload fields, then globals the listener reads.</summary>
    private static IEnumerable<string> ContextKeys(FixContext c, InvocationExpressionSyntax call)
    {
        HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (SyntaxNode loop in call.Ancestors())
        {
            switch (loop)
            {
                case ForStatementSyntax { Declaration: { } declaration }:
                    foreach (VariableDeclaratorSyntax v in declaration.Variables)
                        if (c.Model.GetDeclaredSymbol(v) is ILocalSymbol local && IsKeyType(local.Type) && seen.Add(local.Name)) yield return local.Name;
                    break;
                case ForEachStatementSyntax each when c.Model.GetDeclaredSymbol(each) is { } local:
                    if (IsKeyType(local.Type))
                    {
                        if (seen.Add(local.Name)) yield return local.Name;
                    }
                    else if (IsEventPayload(c, each) && local.Type is INamedTypeSymbol payload)
                    {
                        // The fields of an event payload record, in declaration order.
                        foreach (IPropertySymbol? property in payload.GetMembers().OfType<IPropertySymbol>().Where(p => !p.IsStatic && p.Name != "EqualityContract"))
                            if (IsKeyType(property.Type) && seen.Add($"{local.Name}.{property.Name}")) yield return $"{local.Name}.{property.Name}";
                    }
                    break;
                case ForEachVariableStatementSyntax deconstruct:
                    foreach (SingleVariableDesignationSyntax designation in deconstruct.Variable.DescendantNodes().OfType<SingleVariableDesignationSyntax>())
                        if (c.Model.GetDeclaredSymbol(designation) is ILocalSymbol local && IsKeyType(local.Type) && seen.Add(local.Name)) yield return local.Name;
                    break;
            }
        }

        // Wave-like globals: integer and enum globals the enclosing listener already reads.
        MethodDeclarationSyntax? method = call.Ancestors().OfType<MethodDeclarationSyntax>().LastOrDefault();
        if (method is null || c.Analysis.ReactionIn(c.Fragment) is not { } listener) yield break;

        // What triggered the run: the value written or changed, or the fields of that value.
        foreach (TriggerDecl? trigger in listener.Triggers.Where(t => !Ripple.Builtins.BuiltinNames.Inputs.ContainsKey(t.Variable)))
        {
            IParameterSymbol? parameter = listener.Symbol.Parameters.FirstOrDefault(p => p.Name == trigger.Variable);
            if (parameter?.Type is not INamedTypeSymbol parameterType) continue;
            (string? access, ITypeSymbol? type) = trigger.Form switch
            {
                TriggerForm.Written => ($"{parameter.Name}.Value", parameterType.TypeArguments.FirstOrDefault()),
                TriggerForm.Changed => ($"{parameter.Name}.New", parameterType.TypeArguments.FirstOrDefault()),
                _ => (parameter.Name, (ITypeSymbol)parameterType),
            };
            if (type is null) continue;
            if (IsKeyType(type)) { if (seen.Add(access)) yield return access; continue; }
            if (type is not INamedTypeSymbol { IsRecord: true } record) continue;
            foreach (IPropertySymbol? property in record.GetMembers().OfType<IPropertySymbol>().Where(p => !p.IsStatic && p.Name != "EqualityContract"))
                if (IsKeyType(property.Type) && seen.Add($"{access}.{property.Name}")) yield return $"{access}.{property.Name}";
        }
        foreach (string read in listener.Reads)
        {
            if (!c.Analysis.Variables.TryGetValue(read, out VariableDecl? variable) || variable.Kind != VariableKind.Global) continue;
            if (variable.ValueType is { } type && (type.TypeKind == TypeKind.Enum || type.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64)
                && seen.Add(read))
                yield return read;
        }
    }

    private static bool IsEventPayload(FixContext c, ForEachStatementSyntax each) =>
        c.Model.GetTypeInfo(each.Expression).Type is INamedTypeSymbol { Name: "Event", ContainingNamespace: var ns } && ns.ToDisplayString() == "Ripple.Builtins";

    /// <summary>A type ChaosKey converts from, except Entity.</summary>
    private static bool IsKeyType(ITypeSymbol type) =>
        type.TypeKind == TypeKind.Enum ||
        type.SpecialType is SpecialType.System_Int32 or SpecialType.System_Int64 or SpecialType.System_Single or SpecialType.System_Double
            or SpecialType.System_Boolean or SpecialType.System_String or SpecialType.System_Int16 or SpecialType.System_Byte ||
        type is { Name: "Vector2", ContainingNamespace: var ns } && ns.ToDisplayString() == "System.Numerics";
}
