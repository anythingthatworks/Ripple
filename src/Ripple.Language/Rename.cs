using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Rename;
using Microsoft.CodeAnalysis.Text;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Language;

public sealed partial class LanguageService
{
    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex IdentifierPattern();

    /// <summary>Whether the symbol under the cursor can be renamed, and the range and name the rename box starts from (C9).</summary>
    public async Task<RenamePrepareResult> PrepareRenameAsync(LangRequest request, CancellationToken ct = default)
    {
        var (symbol, token, snap, error) = await RenameTarget(request, ct);
        if (error is not null) return new(null, null, error);
        return new(snap!.ToRange(token.Span), symbol!.Name, null);
    }

    /// <summary>
    /// Renames the symbol under the cursor across the program with Roslyn's renamer, on a solution that includes the
    /// buffer. Returns the edits (for the preview) and, for applying, every changed fragment's new text, the file renames
    /// (a top-level declaration's file is named after it, RP003) and the state renames (program variables keep values).
    /// </summary>
    public async Task<RenameResult> RenameAsync(LangRequest request, string newName, CancellationToken ct = default) =>
        await RenameAsync(request, newName, allow: null, ct);

    /// <param name="allow">A taken name that is allowed anyway (renaming a declaration to its file's name, RP003).</param>
    internal async Task<RenameResult> RenameAsync(LangRequest request, string newName, string? allow, CancellationToken ct)
    {
        static RenameResult Refuse(string error) => new([], [], error, new Dictionary<string, string>(), new Dictionary<string, string>());

        var (symbol, _, snap, error) = await RenameTarget(request, ct);
        if (error is not null) return Refuse(error);
        if (NameProblem(newName, symbol!, snap!, allow) is { } problem) return Refuse(problem);
        if (newName == symbol!.Name) return Refuse("That is already its name.");

        Solution renamed;
        try
        {
            renamed = await Renamer.RenameSymbolAsync(snap!.Solution, symbol, new SymbolRenameOptions(), newName, ct);
            // A variable is also the name of every parameter that stands for it: a trigger (int Score) or a per-entity
            // parameter (ref Vector2 Position). Those are parameters, not references: rename them one at a time with it.
            if (symbol is IFieldSymbol && RippleSymbols.VariableKind(symbol) is "global" or "component")
                renamed = await RenameVariableParameters(renamed, snap, symbol.Name, newName, ct);
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return Refuse($"Rename failed: {e.Message}");
        }

        var edits = new List<FragmentEdit>();
        var texts = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (fragment, id) in snap.Documents)
        {
            var before = snap.Solution.GetDocument(id)!;
            var after = renamed.GetDocument(id)!;
            var changes = (await after.GetTextChangesAsync(before, ct)).ToList();
            if (changes.Count == 0) continue;
            var fragmentText = SourceText.From(snap.TextOf(fragment));
            foreach (var change in changes)
            {
                if (MapSpan(fragmentText, change.Span) is not { } range)
                    return Refuse($"Rename failed: it would change code outside fragment '{fragment}'.");
                edits.Add(new FragmentEdit(fragment, range, change.NewText ?? ""));
            }
            var newText = (await after.GetTextAsync(ct)).ToString();
            if (!newText.StartsWith(Analyzer.WrapperPrefix, StringComparison.Ordinal) || !newText.EndsWith(Analyzer.WrapperSuffix, StringComparison.Ordinal))
                return Refuse($"Rename failed: it would change the wrapper around fragment '{fragment}'.");
            texts[fragment] = newText[Prefix..^Analyzer.WrapperSuffix.Length];
        }

        var fileRenames = new List<FileRename>();
        var declaringFragment = TopLevelFragment(symbol, snap);
        if (declaringFragment == symbol.Name) fileRenames.Add(new FileRename(symbol.Name, newName));

        var stateRenames = new Dictionary<string, string>(StringComparer.Ordinal);
        if (RippleSymbols.VariableKind(symbol) is "global" or "component" or "event") stateRenames[symbol.Name] = newName;

        // The renamed program must analyze no worse than the original (Roslyn resolves most conflicts, not all).
        var changes2 = texts.ToDictionary(t => t.Key, t => (string?)t.Value, StringComparer.Ordinal);
        if (!changes2.ContainsKey(snap.Fragment)) changes2[snap.Fragment] = snap.Text;
        foreach (var r in fileRenames)
        {
            changes2[r.To] = changes2.GetValueOrDefault(r.From) ?? snap.TextOf(r.From);
            changes2[r.From] = null;
        }
        var beforeErrors = AnalyzeBuffer(snap.Fragment, snap.Text).Diagnostics.Count(d => d.IsError);
        var afterErrors = AnalyzeWith(snap.DiskTexts, changes2).Diagnostics.Count(d => d.IsError);
        if (afterErrors > beforeErrors) return Refuse($"Renaming to '{newName}' would introduce errors (a name conflict?); nothing was changed.");

        return new RenameResult(edits, fileRenames, null, texts, stateRenames);
    }

    private async Task<(ISymbol? Symbol, SyntaxToken Token, Snapshot? Snap, string? Error)> RenameTarget(LangRequest request, CancellationToken ct)
    {
        var snap = Take(request);
        var position = snap.ToDocument(request.Line, request.Column);
        var root = (await snap.Document.GetSyntaxRootAsync(ct))!;
        var model = (await snap.Document.GetSemanticModelAsync(ct))!;
        var token = RippleSymbols.IdentifierAt(root, position);
        if (!token.IsKind(SyntaxKind.IdentifierToken)) return (null, token, snap, "Put the cursor on a name to rename it.");
        var symbol = RippleSymbols.SymbolAt(model, token, ct);
        if (symbol is IMethodSymbol { ReducedFrom: { } reduced }) symbol = reduced;
        if (symbol is null) return (null, token, snap, $"'{token.Text}' is not a name Ripple knows.");
        if (RippleSymbols.IsBuiltin(symbol)) return (null, token, snap, $"'{symbol.Name}' is built in to Ripple and cannot be renamed.");
        if (!RippleSymbols.IsInProgram(symbol) || symbol.Locations.Any(l => !l.IsInSource))
            return (null, token, snap, $"'{symbol.Name}' is not declared in this program (it comes from .NET), so it cannot be renamed.");
        if (!symbol.Locations.Where(l => l.IsInSource).All(l => snap.Solution.GetDocument(l.SourceTree) is { } d && snap.FragmentOf(d.Id) is not null))
            return (null, token, snap, $"'{symbol.Name}' is declared outside the program's fragments.");
        // A parameter named after a variable stands for it: renaming it renames the variable.
        if (symbol is IParameterSymbol p && StandsForVariable(p) is { } variable) symbol = variable;
        else if (symbol is IParameterSymbol { ContainingSymbol: IMethodSymbol { ReturnsVoid: true } owner } input
                 && RippleSymbols.IsProgramClass(owner.ContainingType) && Ripple.Builtins.BuiltinNames.Inputs.ContainsKey(input.Name))
            return (null, token, snap, $"'{input.Name}' is built in to Ripple and cannot be renamed: this parameter is a trigger on it.");
        return (symbol, token, snap, null);
    }

    /// <summary>The variable a function parameter is named after (a trigger or a per-entity parameter), if any.</summary>
    private static IFieldSymbol? StandsForVariable(IParameterSymbol p) =>
        p.ContainingSymbol is IMethodSymbol { ReturnsVoid: true } owner && RippleSymbols.IsProgramClass(owner.ContainingType)
            ? owner.ContainingType.GetMembers(p.Name).OfType<IFieldSymbol>().FirstOrDefault(f => !f.IsConst)
            : null;

    private static async Task<Solution> RenameVariableParameters(Solution solution, Snapshot snap, string oldName, string newName, CancellationToken ct)
    {
        foreach (var (_, id) in snap.Documents)
        {
            // Each rename makes new symbols, so look the next parameter up again after every one.
            for (var guard = 0; guard < 16; guard++)
            {
                var document = solution.GetDocument(id)!;
                var root = (await document.GetSyntaxRootAsync(ct))!;
                var model = (await document.GetSemanticModelAsync(ct))!;
                var parameter = root.DescendantNodes().OfType<Microsoft.CodeAnalysis.CSharp.Syntax.ParameterSyntax>()
                    .Where(p => p.Identifier.Text == oldName)
                    .Select(p => model.GetDeclaredSymbol(p, ct))
                    .FirstOrDefault(p => p is not null && p.ContainingSymbol is IMethodSymbol { ReturnsVoid: true } m && RippleSymbols.IsProgramClass(m.ContainingType));
                if (parameter is null) break;
                solution = await Renamer.RenameSymbolAsync(solution, parameter, new SymbolRenameOptions(), newName, ct);
            }
        }
        return solution;
    }

    /// <summary>The fragment a symbol is the top-level declaration of, or null (members, locals, parameters).</summary>
    private static string? TopLevelFragment(ISymbol symbol, Snapshot snap)
    {
        var topLevel = symbol switch
        {
            INamedTypeSymbol t => RippleSymbols.IsProgramClass(t.ContainingType),
            IFieldSymbol or IMethodSymbol => RippleSymbols.IsProgramClass(symbol.ContainingType),
            _ => false,
        };
        if (!topLevel) return null;
        var location = symbol.Locations.FirstOrDefault(l => l.IsInSource);
        return location is null ? null : snap.FragmentOf(snap.Solution.GetDocument(location.SourceTree)!.Id);
    }

    /// <summary>Why a new name is not allowed: not an identifier, reserved (RP017), or taken by another declaration or fragment (RP021).</summary>
    private static string? NameProblem(string newName, ISymbol symbol, Snapshot snap, string? allow = null)
    {
        if (!IdentifierPattern().IsMatch(newName)) return $"'{newName}' is not a C# identifier: use letters, digits and _, not starting with a digit.";
        if (SyntaxFacts.GetKeywordKind(newName) != SyntaxKind.None || SyntaxFacts.GetContextualKeywordKind(newName) is SyntaxKind.VarKeyword)
            return $"'{newName}' is a C# keyword.";
        if (BuiltinNames.IsReserved(newName)) return $"'{newName}' is reserved by Ripple (RP017); choose another name.";
        if (TopLevelFragment(symbol, snap) is not null)
        {
            var a = snap.DiskAnalysis;
            var taken = a.Variables.Keys.Concat(a.Listeners.Keys).Concat(a.Helpers.Keys).Concat(a.DataTypes.Select(d => d.Name))
                .Concat(snap.Documents.Keys);
            if (taken.Any(n => string.Equals(n, newName, StringComparison.OrdinalIgnoreCase) && n != symbol.Name && n != allow))
                return $"'{newName}' is already declared in the program (RP021); choose another name.";
        }
        return null;
    }
}
