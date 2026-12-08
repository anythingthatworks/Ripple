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
        int open = method.ParameterList.OpenParenToken.Span.End - LanguageService.Prefix;
        return (new TextSpan(open, 0), method.ParameterList.Parameters.Count == 0 ? parameter : parameter + ", ");
    }

    /// <summary>The program and input variables a function's body reads, in order of first use (not components).</summary>
    public static IEnumerable<Candidate> ReadVariables(FixContext c, MethodDeclarationSyntax method)
    {
        HashSet<string> seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (IdentifierNameSyntax id in method.Body?.DescendantNodes().OfType<IdentifierNameSyntax>() ?? method.ExpressionBody?.DescendantNodes().OfType<IdentifierNameSyntax>() ?? [])
            if (VariableOf(c, id) is { } v && seen.Add(v.Name)) yield return v;
    }

    /// <summary>The global or input variable an identifier reads, if it is one.</summary>
    public static Candidate? VariableOf(FixContext c, IdentifierNameSyntax id)
    {
        ISymbol? symbol = c.Model.GetSymbolInfo(id).Symbol;
        return symbol switch
        {
            IFieldSymbol { IsConst: false } f when RippleSymbols.IsProgramClass(f.ContainingType) && RippleSymbols.TableKind(f.Type) is null =>
                new Candidate(f.Name, f.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)),
            IPropertySymbol p when RippleSymbols.IsBuiltin(p) && BuiltinNames.Inputs.TryGetValue(p.Name, out string? type) => new Candidate(p.Name, type),
            _ => null,
        };
    }

    /// <summary>
    /// Edits that change a reaction's trigger, and so its key: the fragment is written under its new key's name (REACTIONS_SPEC
    /// 10), or edited in place when the name stays.
    /// </summary>
    public static CodeActionResult Rekey(FixContext c, IEnumerable<(TextSpan Span, string Text)> edits)
    {
        List<(TextSpan Span, string Text)> list = edits.ToList();
        string text = FixContext.Apply(c.Text, list);
        List<FileOp> ops = Reactions.Store(c, c.Fragment, text);
        return ops.Count == 1 ? c.Edit(list) : FixContext.Files(ops);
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
        foreach ((RippleDiagnostic _, MethodDeclarationSyntax? method) in Functions(c))
        foreach ((string? parameter, string? title, bool preferred) in Choices(c, method))
            yield return new CodeActionDto($"{Prefix}{parameter}", title, "quickfix", Codes.NoTrigger, preferred);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal)) return Task.FromResult<CodeActionResult?>(null);
        string parameter = id[Prefix.Length..];
        MethodDeclarationSyntax? method = Functions(c).Select(f => f.Method).FirstOrDefault(m => Choices(c, m).Any(x => x.Parameter == parameter));
        if (method is null) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("That function has a trigger now."));
        return Task.FromResult<CodeActionResult?>(Triggers.Rekey(c, [Triggers.AddParameter(method, parameter)]));
    }

    private static IEnumerable<(RippleDiagnostic Diagnostic, MethodDeclarationSyntax Method)> Functions(FixContext c)
    {
        foreach (RippleDiagnostic? d in c.Diagnostics.Where(d => d.Code == Codes.NoTrigger && d.Line > 0))
            if (Triggers.MethodAt(c, c.OffsetOf(d.Line, d.Column)) is { } method) yield return (d, method);
    }

    private static IEnumerable<(string Parameter, string Title, bool Preferred)> Choices(FixContext c, MethodDeclarationSyntax method)
    {
        yield return ("Written<float> DeltaTime", "Run every frame (on every write to DeltaTime)", true);
        foreach (Triggers.Candidate? v in Triggers.ReadVariables(c, method).Where(v => v.Name != "DeltaTime").Take(MaxVariables))
        {
            yield return ($"{v.Type} {v.Name}", $"Run when {v.Name} changes", false);
            if (!c.Analysis.Definitions.ContainsKey(v.Name))
                yield return ($"Written<{v.Type}> {v.Name}", $"Run on every write to {v.Name}", false);
        }
    }
}

/// <summary>
/// A refactoring on a read of a variable inside a reaction: <b>Trigger on X</b>, as <c>T X</c> (runs when it changes),
/// <c>Changed&lt;T&gt; X</c> or <c>Written&lt;T&gt; X</c> (REACTIONS_SPEC 9.2). A reaction has one trigger, so X becomes
/// it: added when there is none, or in place of a plain one (whose name then reads the variable, as before).
/// </summary>
internal sealed class ReadToTriggerFix : ICodeFix
{
    private const string Prefix = "read-to-trigger:";

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        if (Target(c) is not var (_, variable, reaction, _)) yield break;
        foreach ((string? parameter, string? title) in Choices(c, variable, reaction))
            yield return new CodeActionDto($"{Prefix}{parameter}", title, "refactor", null, false);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal)) return Task.FromResult<CodeActionResult?>(null);
        string parameter = id[Prefix.Length..];
        if (Target(c) is not var (method, variable, reaction, old) || Choices(c, variable, reaction).All(x => x.Parameter != parameter))
            return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("That read is no longer there."));
        if (old is null) return Task.FromResult<CodeActionResult?>(Triggers.Rekey(c, [Triggers.AddParameter(method, parameter)]));
        TextSpan span = new TextSpan(old.SpanStart - LanguageService.Prefix, old.Span.Length);
        return Task.FromResult<CodeActionResult?>(Triggers.Rekey(c, [(span, parameter)]));
    }

    private static (MethodDeclarationSyntax Method, Triggers.Candidate Variable, ListenerDecl Reaction, ParameterSyntax? Replaced)? Target(FixContext c)
    {
        SyntaxToken token = c.Root.FindToken(c.Span.Start + LanguageService.Prefix);
        if (token.Parent is not IdentifierNameSyntax id || Triggers.VariableOf(c, id) is not { } variable) return null;
        MethodDeclarationSyntax? method = id.AncestorsAndSelf().OfType<MethodDeclarationSyntax>().FirstOrDefault();
        if (method is null || c.Analysis.ReactionIn(c.Fragment) is not { } reaction) return null;
        if (reaction.Triggers.Any(t => t.Variable == variable.Name)) return null; // already the trigger
        if (id.Parent is AssignmentExpressionSyntax a && a.Left == id) return null; // a write, not a read
        if (reaction.Triggers.Count > 1) return null;
        ParameterSyntax? replaced = null;
        if (reaction.Triggers.Count == 1)
        {
            // Only a plain trigger can be replaced: its name keeps meaning the same variable in the body.
            if (reaction.Triggers[0] is not { Form: TriggerForm.Value, Next: false } current) return null;
            replaced = method.ParameterList.Parameters.FirstOrDefault(p => p.Identifier.Text == current.Variable && p.Modifiers.Count == 0);
            if (replaced is null) return null;
        }
        return (method, variable, reaction, replaced);
    }

    private static IEnumerable<(string Parameter, string Title)> Choices(FixContext c, Triggers.Candidate v, ListenerDecl reaction)
    {
        string instead = reaction.Triggers.Count == 1 ? $" instead of {reaction.Triggers[0].Variable}" : "";
        yield return ($"{v.Type} {v.Name}", $"Trigger on {v.Name}{instead}: run when it changes ({v.Type} {v.Name})");
        yield return ($"Changed<{v.Type}> {v.Name}", $"Trigger on {v.Name}{instead}: run when it changes, with old and new (Changed<{v.Type}>)");
        // A defined variable is never written, so it has no writes to run on.
        if (!c.Analysis.Definitions.ContainsKey(v.Name))
            yield return ($"Written<{v.Type}> {v.Name}", $"Trigger on {v.Name}{instead}: run on every write (Written<{v.Type}>)");
    }
}
