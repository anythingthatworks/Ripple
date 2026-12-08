using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Language.Fixes;

/// <summary>Reading and rewriting a reaction fragment, shared by the fixes below.</summary>
internal static class Reactions
{
    /// <summary>A fragment's declaration, parsed inside the analyzer's wrapper (subtract <see cref="LanguageService.Prefix"/> from positions).</summary>
    public static T? Member<T>(string text) where T : MemberDeclarationSyntax =>
        CSharpSyntaxTree.ParseText(LanguageService.Wrap(text), RoslynSetup.ParseOptions).GetRoot().DescendantNodes().OfType<ClassDeclarationSyntax>()
            .FirstOrDefault()?.Members.OfType<T>().FirstOrDefault();

    public static MethodDeclarationSyntax? Method(string text) => Member<MethodDeclarationSyntax>(text);

    /// <summary>A declaration's leading comments, without the wrapper's line directive.</summary>
    public static string Comments(MemberDeclarationSyntax member) =>
        string.Concat(member.GetLeadingTrivia().Where(t => !t.IsDirective).Select(t => t.ToFullString())).TrimStart('\r', '\n');

    /// <summary>The body's statements as text, one block's inside (an expression body becomes a statement).</summary>
    public static string BodyText(MethodDeclarationSyntax method)
    {
        if (method.ExpressionBody is { } arrow) return arrow.Expression + ";";
        if (method.Body is not { } body) return "";
        string text = body.ToFullString();
        int open = text.IndexOf('{');
        int close = text.LastIndexOf('}');
        return open < 0 || close <= open ? "" : text[(open + 1)..close].Trim('\r', '\n').TrimEnd();
    }

    /// <summary>Re-indents a block of statements to four spaces.</summary>
    public static string Indent(string statements)
    {
        string[] lines = statements.Replace("\r\n", "\n").Split('\n');
        int margin = lines.Where(l => l.Trim().Length > 0).Select(l => l.Length - l.TrimStart().Length).DefaultIfEmpty(0).Min();
        return string.Join("\n", lines.Select(l => l.Trim().Length == 0 ? "" : "    " + l[Math.Min(margin, l.Length)..]));
    }

    /// <summary>
    /// Writes changed fragments, each under the name its key gives it once all the changes are made (REACTIONS_SPEC 10):
    /// a reaction or definition part whose key changed moves to its new name.
    /// </summary>
    public static List<FileOp> Store(FixContext c, IReadOnlyDictionary<string, string> changes)
    {
        ProgramAnalysis analysis = LanguageService.AnalyzeWith(c.Snap.DiskTexts, changes.ToDictionary(x => x.Key, x => (string?)x.Value, StringComparer.Ordinal));
        List<FileOp> ops = new List<FileOp>();
        HashSet<string> taken = new HashSet<string>(c.Snap.Documents.Keys.Concat(changes.Keys), StringComparer.OrdinalIgnoreCase);
        foreach ((string? fragment, string? text) in changes)
        {
            string name = analysis.ExpectedFragmentNames.GetValueOrDefault(fragment, fragment);
            bool keyed = analysis.ReactionIn(fragment) is not null || analysis.Definitions.Values.Any(d => d.Parts.Any(p => p.Fragment == fragment));
            if (name == fragment || !keyed || taken.Contains(name)) ops.Add(new FileOp(FileOp.Write, fragment, text));
            else
            {
                ops.Add(new FileOp(FileOp.Write, name, text));
                ops.Add(new FileOp(FileOp.Delete, fragment));
                taken.Add(name);
            }
        }
        return ops;
    }

    public static List<FileOp> Store(FixContext c, string fragment, string text) => Store(c, new Dictionary<string, string> { [fragment] = text });

    public static bool HasReturn(SyntaxNode body) =>
        body.DescendantNodes(n => n is not (LambdaExpressionSyntax or AnonymousMethodExpressionSyntax or LocalFunctionStatementSyntax))
            .OfType<ReturnStatementSyntax>().Any();
}

/// <summary>
/// RP036, two reactions with the same key: <b>Merge into one block</b> (REACTIONS_SPEC 4.2, 9.2). The bodies are
/// concatenated in fragment-name order under one parameter list (a component taken by <c>ref</c> anywhere is taken by
/// <c>ref</c>); an early <c>return</c> in a body that is not last only ends that body.
/// </summary>
internal sealed class MergeReactionsFix : ICodeFix
{
    private const string Id = "rp036-merge";

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        if (Others(c).Count == 0) yield break;
        yield return new CodeActionDto(Id, "Merge the reactions with this key into one block", "quickfix", Codes.DuplicateKey, true);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (id != Id) return Task.FromResult<CodeActionResult?>(null);
        List<string> others = Others(c);
        if (others.Count == 0) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("No other reaction has this key any more."));
        List<string> fragments = others.Append(c.Fragment).Distinct().OrderBy(f => f, StringComparer.Ordinal).ToList();
        List<(string Fragment, MethodDeclarationSyntax? Method)> methods = fragments.Select(f => (Fragment: f, Method: Reactions.Method(c.TextOf(f)))).ToList();
        if (methods.Any(m => m.Method is null)) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("A reaction with this key could not be read."));
        string merged = Merge(methods.Select(m => m.Method!).ToList());

        string? key = c.Analysis.ReactionIn(c.Fragment)?.Key?.Id;
        string target = key is not null && (fragments.Contains(key) || !c.FragmentExists(key)) ? key : fragments[0];
        List<FileOp> ops = new List<FileOp> { new(FileOp.Write, target, merged) };
        ops.AddRange(fragments.Where(f => f != target).Select(f => new FileOp(FileOp.Delete, f)));
        return Task.FromResult<CodeActionResult?>(FixContext.Files(ops));
    }

    /// <summary>The other fragments whose reaction has the same key as this one.</summary>
    private static List<string> Others(FixContext c)
    {
        if (!c.Diagnostics.Any(d => d.Code == Codes.DuplicateKey) || c.Analysis.ReactionIn(c.Fragment)?.Key is not { } key) return [];
        return c.Analysis.Source.Fragments.Select(f => f.Name)
            .Where(f => f != c.Fragment && c.Analysis.ReactionIn(f)?.Key is { } other && other.Id == key.Id).ToList();
    }

    internal static string Merge(IReadOnlyList<MethodDeclarationSyntax> methods)
    {
        // One parameter per name: the first one's form, with ref winning over in.
        List<ParameterSyntax> parameters = new List<ParameterSyntax>();
        foreach (ParameterSyntax? p in methods.SelectMany(m => m.ParameterList.Parameters))
        {
            int existing = parameters.FindIndex(x => x.Identifier.Text == p.Identifier.Text || IsEntity(x) && IsEntity(p));
            if (existing < 0) parameters.Add(p);
            else if (p.Modifiers.Any(SyntaxKind.RefKeyword) && !parameters[existing].Modifiers.Any(SyntaxKind.RefKeyword)) parameters[existing] = p;
        }
        string? entity = parameters.FirstOrDefault(IsEntity)?.Identifier.Text;

        IEnumerable<string> comments = methods.Select(m => Reactions.Comments(m).Trim()).Where(t => t.Length > 0).Distinct();
        StringBuilder sb = new StringBuilder();
        foreach (string? comment in comments) sb.Append(comment).Append('\n');
        sb.Append("void On(").Append(string.Join(", ", parameters.Select(p => p.ToString().Trim()))).Append(")\n{\n");
        for (int i = 0; i < methods.Count; i++)
        {
            MethodDeclarationSyntax m = methods[i];
            string body = Reactions.BodyText(m);
            if (i < methods.Count - 1 && m.Body is { } block && Reactions.HasReturn(block))
            {
                // An early return ends only this body: jump past it instead.
                string label = $"after{i + 1}";
                body = ReplaceReturns(block, $"goto {label};") + $"\n{label}:;";
            }
            // A body that names the entity differently gets the merged name as its own.
            if (entity is not null && m.ParameterList.Parameters.FirstOrDefault(IsEntity)?.Identifier.Text is { } own && own != entity)
                body = $"Entity {own} = {entity};\n" + body;
            if (i > 0) sb.Append('\n');
            sb.Append(Reactions.Indent(body)).Append('\n');
        }
        return sb.Append("}\n").ToString();
    }

    private static bool IsEntity(ParameterSyntax p) => p.Type?.ToString() == "Entity" && p.Modifiers.Count == 0;

    private static string ReplaceReturns(BlockSyntax block, string replacement)
    {
        int start = block.OpenBraceToken.Span.End;
        string text = block.SyntaxTree.GetText().ToString(new Microsoft.CodeAnalysis.Text.TextSpan(start, block.CloseBraceToken.SpanStart - start));
        List<ReturnStatementSyntax> returns = block.DescendantNodes(n => n is not (LambdaExpressionSyntax or AnonymousMethodExpressionSyntax or LocalFunctionStatementSyntax))
            .OfType<ReturnStatementSyntax>().OrderByDescending(r => r.SpanStart).ToList();
        StringBuilder sb = new StringBuilder(text);
        foreach (ReturnStatementSyntax? r in returns) sb.Remove(r.SpanStart - start, r.Span.Length).Insert(r.SpanStart - start, replacement);
        return sb.ToString().Trim('\r', '\n').TrimEnd();
    }
}

/// <summary>
/// RP030, a trigger loop: one fix per link, <b>Wait a frame at …</b>, which turns that reaction's trigger into
/// <c>Next&lt;…&gt;</c> (REACTIONS_SPEC 6.3). Member accesses on the trigger parameter move under <c>.Value</c>.
/// </summary>
internal sealed class BreakLoopFix : ICodeFix
{
    private const string Prefix = "rp030-next:";

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        foreach ((string? variable, string? reaction, string? label) in Links(c))
            yield return new CodeActionDto($"{Prefix}{reaction}", $"Wait a frame at '{label}': it then runs at the start of the next frame after {variable} changes",
                "quickfix", Codes.TriggerLoop, false);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal)) return Task.FromResult<CodeActionResult?>(null);
        string reactionId = id[Prefix.Length..];
        if (!Links(c).Any(l => l.Reaction == reactionId) || !c.Analysis.Listeners.TryGetValue(reactionId, out ListenerDecl? reaction))
            return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("That loop is gone."));
        string text = c.TextOf(reaction.Fragment);
        if (WithNext(text, reaction.Triggers[0].Variable) is not { } changed)
            return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("That trigger could not be changed."));
        return Task.FromResult<CodeActionResult?>(FixContext.Files(Reactions.Store(c, reaction.Fragment, changed)));
    }

    private static IEnumerable<(string Variable, string Reaction, string Label)> Links(FixContext c)
    {
        // Offered from any reaction in the loop (the diagnostic is reported on one of them).
        string? here = c.Analysis.ReactionIn(c.Fragment)?.Name;
        if (here is null && !c.Diagnostics.Any(d => d.Code == Codes.TriggerLoop)) yield break;
        foreach (GraphLoop? loop in c.Analysis.Graph.Loops.Where(l => l.Links.Count > 0 && (here is null || l.Path.Contains(here) || l.Links.Any(k => k.Reaction == here))))
        foreach ((string? variable, string? reaction) in loop.Links)
            if (c.Analysis.Listeners.TryGetValue(reaction, out ListenerDecl? r) && r.Triggers.Count == 1 && !r.Triggers[0].Next)
                yield return (variable, reaction, r.Label);
    }

    /// <summary>The fragment with its trigger parameter wrapped in <c>Next&lt;…&gt;</c>.</summary>
    internal static string? WithNext(string text, string variable)
    {
        MethodDeclarationSyntax? method = Reactions.Method(text);
        ParameterSyntax? parameter = method?.ParameterList.Parameters.FirstOrDefault(p => p.Identifier.Text == variable && p.Modifiers.Count == 0);
        if (method is null || parameter?.Type is not { } type) return null;
        int at = LanguageService.Prefix;
        List<(int Start, int Length, string Text)> edits = new List<(int Start, int Length, string Text)> { (type.SpanStart - at, type.Span.Length, $"Next<{type}>") };
        // X.Member now reads X.Value.Member; plain uses convert implicitly.
        foreach (IdentifierNameSyntax? id in method.DescendantNodes().OfType<IdentifierNameSyntax>().Where(i => i.Identifier.Text == variable))
            if (id.Parent is MemberAccessExpressionSyntax access && access.Expression == id)
                edits.Add((id.Span.End - at, 0, ".Value"));
        StringBuilder sb = new StringBuilder(text);
        foreach ((int start, int length, string? replacement) in edits.OrderByDescending(e => e.Start)) sb.Remove(start, length).Insert(start, replacement);
        return sb.ToString();
    }
}

/// <summary>
/// A refactoring on a reaction whose body only computes one global variable from what it reads: <b>Turn into a
/// definition</b> (REACTIONS_SPEC 9.2). The variable's declaration becomes <c>T X =&gt; expression;</c> and the reaction
/// goes away.
/// </summary>
internal sealed class ConvertToDefinitionFix : ICodeFix
{
    private const string Id = "reaction-to-definition";

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        if (Target(c) is not { } t) yield break;
        yield return new CodeActionDto(Id, $"Turn into a definition of {t.Variable}", "refactor", null, false);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (id != Id) return Task.FromResult<CodeActionResult?>(null);
        if (Target(c) is not { } t) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("This reaction no longer only computes one variable."));
        string declaration = c.TextOf(t.Fragment);
        FieldDeclarationSyntax? field = Reactions.Member<FieldDeclarationSyntax>(declaration);
        if (field is null) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail($"{t.Variable}'s declaration could not be read."));
        string comment = Reactions.Comments(field).TrimStart();
        string definition = $"{comment}{field.Declaration.Type} {t.Variable} => {t.Expression};\n";
        return Task.FromResult<CodeActionResult?>(FixContext.Files([new FileOp(FileOp.Write, t.Fragment, definition), new FileOp(FileOp.Delete, c.Fragment)]));
    }

    private sealed record Conversion(string Variable, string Fragment, string Expression);

    private static Conversion? Target(FixContext c)
    {
        if (c.Analysis.ReactionIn(c.Fragment) is not { Kind: not ListenerKind.PerEntity, HasEntityParam: false } reaction) return null;
        if (reaction.Writes.Count != 1 || reaction.SpawnInitWrites.Count > 0) return null;
        string variable = reaction.Writes.Single();
        if (!c.Analysis.Variables.TryGetValue(variable, out VariableDecl? decl) || decl.IsDefined || decl.PerEntity || decl.Fragment is not { } fragment) return null;
        if (c.Analysis.Graph.Edges.Count(e => e.To == variable && e.Kind == EdgeKinds.Write) != 1) return null; // another reaction writes it too
        MethodDeclarationSyntax? method = Reactions.Method(c.Text);
        AssignmentExpressionSyntax? statement = method?.ExpressionBody?.Expression as AssignmentExpressionSyntax
            ?? (method?.Body?.Statements is [ExpressionStatementSyntax { Expression: AssignmentExpressionSyntax a }] ? a : null);
        if (statement is not { RawKind: (int)SyntaxKind.SimpleAssignmentExpression, Left: IdentifierNameSyntax target } || target.Identifier.Text != variable) return null;
        if (statement.Right.DescendantNodesAndSelf().OfType<InvocationExpressionSyntax>().Any(i => i.Expression.ToString() is "Spawn" or "Destroy")) return null;
        // The trigger's value is the variable's settled value, which a definition reads directly.
        TriggerDecl? trigger = reaction.Triggers.FirstOrDefault();
        string expression = statement.Right.ToString();
        if (trigger is not null && trigger.Form != TriggerForm.Value)
        {
            if (statement.Right.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Any(i => i.Identifier.Text == trigger.Variable
                    && !(i.Parent is MemberAccessExpressionSyntax { Name.Identifier.Text: "Value" or "New" } m && m.Expression == i)))
                return null;
            expression = expression.Replace($"{trigger.Variable}.Value", trigger.Variable).Replace($"{trigger.Variable}.New", trigger.Variable);
        }
        return new Conversion(variable, fragment, expression);
    }
}

/// <summary>
/// RP026, a reaction with several triggers: <b>React to a definition that combines them</b> (REACTIONS_SPEC 2, 9.2). A new
/// definition holds the trigger values together, and the reaction triggers on it; the body unpacks them under the same names.
/// </summary>
internal sealed class CombineTriggersFix : ICodeFix
{
    private const string Id = "combine-triggers";

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        if (Target(c) is not { } t) yield break;
        yield return new CodeActionDto(Id, $"React to a definition that combines {string.Join(" and ", t.Triggers.Select(x => x.Identifier.Text))} ({t.Name})", "quickfix", Codes.MixedTriggers, true);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (id != Id) return Task.FromResult<CodeActionResult?>(null);
        if (Target(c) is not { } t) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("This reaction no longer has several triggers."));
        List<string> names = t.Triggers.Select(p => p.Identifier.Text).ToList();
        string tuple = $"({string.Join(", ", t.Triggers.Select(p => $"{p.Type} {p.Identifier.Text}"))})";
        string definition = $"// {string.Join(" and ", names)} together: one value that changes when any of them does.\n{tuple} {t.Name} => ({string.Join(", ", names)});\n";

        // The reaction: the first trigger becomes the combined one, the others go, and the body unpacks the values.
        string text = c.Text;
        MethodDeclarationSyntax method = t.Method;
        StringBuilder sb = new StringBuilder(text);
        string unpack = $"\n        {tuple} = {t.Name};";
        if (method.Body is { } body) sb.Insert(body.OpenBraceToken.Span.End - LanguageService.Prefix, unpack.Replace("\n        ", "\n    "));
        foreach (ParameterSyntax? p in t.Triggers.Skip(1).OrderByDescending(p => p.SpanStart))
        {
            SeparatedSyntaxList<ParameterSyntax> list = method.ParameterList.Parameters;
            int index = list.IndexOf(p);
            TextSpan span = index > 0 ? Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(list.GetSeparator(index - 1).SpanStart, p.Span.End)
                : Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(p.SpanStart, list.GetSeparator(0).Span.End);
            sb.Remove(span.Start - LanguageService.Prefix, span.Length);
        }
        ParameterSyntax first = t.Triggers[0];
        sb.Remove(first.SpanStart - LanguageService.Prefix, first.Span.Length).Insert(first.SpanStart - LanguageService.Prefix, $"{tuple} {t.Name}");
        string reaction = sb.ToString().Replace($"\n        {tuple} =", $"\n    {tuple} =");
        List<FileOp> ops = Reactions.Store(c, new Dictionary<string, string> { [t.Name] = definition, [c.Fragment] = reaction });
        return Task.FromResult<CodeActionResult?>(FixContext.Files(ops));
    }

    private sealed record Combination(MethodDeclarationSyntax Method, IReadOnlyList<ParameterSyntax> Triggers, string Name);

    private static Combination? Target(FixContext c)
    {
        if (!c.Diagnostics.Any(d => d.Code == Codes.MixedTriggers)) return null;
        MethodDeclarationSyntax? method = Triggers.MethodAt(c, c.Span.Start) ?? c.Root.DescendantNodes().OfType<MethodDeclarationSyntax>().FirstOrDefault();
        if (method is null) return null;
        // Plain triggers only (T X): Written and Changed forms carry more than a value.
        List<ParameterSyntax> triggers = method.ParameterList.Parameters.Where(p => p.Modifiers.Count == 0 && p.Type?.ToString() != "Entity"
            && c.Analysis.Variables.ContainsKey(p.Identifier.Text) || BuiltinNames.Inputs.ContainsKey(p.Identifier.Text) && p.Modifiers.Count == 0).ToList();
        if (triggers.Count < 2 || triggers.Any(p => p.Type is GenericNameSyntax { Identifier.Text: "Written" or "Changed" or "Next" })) return null;
        string name = string.Concat(triggers.Select(p => p.Identifier.Text).Take(1)) + string.Concat(triggers.Skip(1).Select(p => "And" + p.Identifier.Text));
        if (c.FragmentExists(name) || c.Analysis.Variables.ContainsKey(name)) return null;
        return new Combination(method, triggers, name);
    }
}
