using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Language.Fixes;

/// <summary>Adding a trigger parameter to a function, shared by the fixes below.</summary>
internal static class Triggers
{
    /// <summary>A variable a function could trigger on: its name and value type (as written in source).</summary>
    public sealed record Candidate(string Name, string Type);

    /// <summary>The edit that adds <paramref name="parameter"/> as the function's first parameter.</summary>
    public static (TextSpan, string) AddParameter(MethodDeclarationSyntax method, string parameter)
    {
        var open = method.ParameterList.OpenParenToken.Span.End - LanguageService.Prefix;
        return (new TextSpan(open, 0), method.ParameterList.Parameters.Count == 0 ? parameter : parameter + ", ");
    }

    /// <summary>The program and input variables a function's body reads, in order of first use (not components).</summary>
    public static IEnumerable<Candidate> ReadVariables(FixContext c, MethodDeclarationSyntax method)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var id in method.Body?.DescendantNodes().OfType<IdentifierNameSyntax>() ?? method.ExpressionBody?.DescendantNodes().OfType<IdentifierNameSyntax>() ?? [])
            if (VariableOf(c, id) is { } v && seen.Add(v.Name)) yield return v;
    }

    /// <summary>The global or input variable an identifier reads, if it is one.</summary>
    public static Candidate? VariableOf(FixContext c, IdentifierNameSyntax id)
    {
        var symbol = c.Model.GetSymbolInfo(id).Symbol;
        return symbol switch
        {
            IFieldSymbol { IsConst: false } f when RippleSymbols.IsProgramClass(f.ContainingType) && RippleSymbols.TableKind(f.Type) is null =>
                new Candidate(f.Name, f.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)),
            IPropertySymbol p when RippleSymbols.IsBuiltin(p) && BuiltinNames.Inputs.TryGetValue(p.Name, out var type) => new Candidate(p.Name, type),
            _ => null,
        };
    }

    public static MethodDeclarationSyntax? MethodAt(FixContext c, int fragmentOffset) =>
        c.Root.FindToken(fragmentOffset + LanguageService.Prefix).Parent?.AncestorsAndSelf().OfType<MethodDeclarationSyntax>().FirstOrDefault();
}

/// <summary>
/// RP025, a function with no trigger: <b>Run every frame</b> (adds <c>Written&lt;float&gt; DeltaTime</c>, preferred), or
/// <b>Run when X changes</b> / <b>Run on every write to X</b> for each variable it reads (TRIGGERS_SPEC 7.4).
/// </summary>
internal sealed class NoTriggerFix : ICodeFix
{
    private const string Prefix = "rp025-trigger:";
    private const int MaxVariables = 4;

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        foreach (var (_, method) in Functions(c))
        foreach (var (parameter, title, preferred) in Choices(c, method))
            yield return new CodeActionDto($"{Prefix}{parameter}", title, "quickfix", Codes.NoTrigger, preferred);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal)) return Task.FromResult<CodeActionResult?>(null);
        var parameter = id[Prefix.Length..];
        var method = Functions(c).Select(f => f.Method).FirstOrDefault(m => Choices(c, m).Any(x => x.Parameter == parameter));
        if (method is null) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("That function has a trigger now."));
        return Task.FromResult<CodeActionResult?>(c.Edit([Triggers.AddParameter(method, parameter)]));
    }

    private static IEnumerable<(RippleDiagnostic Diagnostic, MethodDeclarationSyntax Method)> Functions(FixContext c)
    {
        foreach (var d in c.Diagnostics.Where(d => d.Code == Codes.NoTrigger && d.Line > 0))
            if (Triggers.MethodAt(c, c.OffsetOf(d.Line, d.Column)) is { } method) yield return (d, method);
    }

    private static IEnumerable<(string Parameter, string Title, bool Preferred)> Choices(FixContext c, MethodDeclarationSyntax method)
    {
        yield return ("Written<float> DeltaTime", "Run every frame (on every write to DeltaTime)", true);
        foreach (var v in Triggers.ReadVariables(c, method).Where(v => v.Name != "DeltaTime").Take(MaxVariables))
        {
            yield return ($"{v.Type} {v.Name}", $"Run when {v.Name} changes", false);
            yield return ($"Written<{v.Type}> {v.Name}", $"Run on every write to {v.Name}", false);
        }
    }
}

/// <summary>
/// A refactoring on a read of a variable inside a function: <b>Trigger on X</b>, as <c>T X</c> (runs when it changes,
/// with its settled value), <c>Changed&lt;T&gt; X</c> or <c>Written&lt;T&gt; X</c> (TRIGGERS_SPEC 7.4). Only forms the
/// function can take are offered: one on-set trigger, or any number of on-change triggers.
/// </summary>
internal sealed class ReadToTriggerFix : ICodeFix
{
    private const string Prefix = "read-to-trigger:";

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        if (Target(c) is not var (method, variable, function)) yield break;
        foreach (var (parameter, title) in Choices(variable, function))
            yield return new CodeActionDto($"{Prefix}{parameter}", title, "refactor", null, false);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal)) return Task.FromResult<CodeActionResult?>(null);
        var parameter = id[Prefix.Length..];
        if (Target(c) is not var (method, variable, function) || Choices(variable, function).All(x => x.Parameter != parameter))
            return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("That read is no longer there."));
        return Task.FromResult<CodeActionResult?>(c.Edit([Triggers.AddParameter(method, parameter)]));
    }

    private static (MethodDeclarationSyntax Method, Triggers.Candidate Variable, ListenerDecl Function)? Target(FixContext c)
    {
        var token = c.Root.FindToken(c.Span.Start + LanguageService.Prefix);
        if (token.Parent is not IdentifierNameSyntax id || Triggers.VariableOf(c, id) is not { } variable) return null;
        var method = id.AncestorsAndSelf().OfType<MethodDeclarationSyntax>().FirstOrDefault();
        if (method is null || !c.Analysis.Listeners.TryGetValue(method.Identifier.Text, out var function)) return null;
        if (function.Triggers.Any(t => t.Variable == variable.Name)) return null; // already a trigger
        if (id.Parent is AssignmentExpressionSyntax a && a.Left == id) return null; // a write, not a read
        return (method, variable, function);
    }

    private static IEnumerable<(string Parameter, string Title)> Choices(Triggers.Candidate v, ListenerDecl function)
    {
        var onSet = function.Triggers.Any(t => t.Mode == TriggerMode.OnSet);
        if (onSet) yield break; // a function with an on-set trigger cannot take another trigger
        yield return ($"{v.Type} {v.Name}", $"Trigger on {v.Name}: run when it changes ({v.Type} {v.Name})");
        yield return ($"Changed<{v.Type}> {v.Name}", $"Trigger on {v.Name}: run when it changes, with old and new (Changed<{v.Type}>)");
        if (function.Triggers.Count == 0)
            yield return ($"Written<{v.Type}> {v.Name}", $"Trigger on {v.Name}: run on every write (Written<{v.Type}>)");
    }
}
