using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Text;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Language.Fixes;

/// <summary>
/// CS0103 / CS0246 unknown name: <b>Change to Closest</b> for program or built-in names within edit distance 2.
/// Worked out by Ripple; Roslyn's internal code-fix service is not used.
/// </summary>
internal sealed class UnknownNameFix : ICodeFix
{
    private const string Prefix = "unknown-name:";
    private const int MaxDistance = 2;
    private const int MaxSuggestions = 3;

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        foreach ((RippleDiagnostic? diagnostic, TextSpan span, string? name) in Unknown(c))
            foreach (string candidate in Closest(c, name))
                yield return new CodeActionDto($"{Prefix}{diagnostic.Line}:{diagnostic.Column}:{candidate}", $"Change to {candidate}", "quickfix", diagnostic.Message[..6], false);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal)) return Task.FromResult<CodeActionResult?>(null);
        string[] parts = id[Prefix.Length..].Split(':');
        if (parts.Length != 3 || !int.TryParse(parts[0], out int line) || !int.TryParse(parts[1], out int column))
            return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("Malformed action."));
        (RippleDiagnostic Diagnostic, TextSpan Span, string Name) target = Unknown(c).FirstOrDefault(u => u.Diagnostic.Line == line && u.Diagnostic.Column == column);
        if (target.Name is null) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("The name is no longer unknown."));
        return Task.FromResult<CodeActionResult?>(c.Edit([(target.Span, parts[2])]));
    }

    private static IEnumerable<(RippleDiagnostic Diagnostic, TextSpan Span, string Name)> Unknown(FixContext c)
    {
        foreach (RippleDiagnostic? d in c.Diagnostics.Where(d => d.Code == Codes.CompileError && (d.Message.StartsWith("CS0103:") || d.Message.StartsWith("CS0246:")) && d.Line > 0))
        {
            int offset = c.OffsetOf(d.Line, d.Column);
            SyntaxToken token = c.Root.FindToken(offset + LanguageService.Prefix);
            if (!token.IsKind(SyntaxKind.IdentifierToken)) continue;
            yield return (d, new TextSpan(token.SpanStart - LanguageService.Prefix, token.Span.Length), token.Text);
        }
    }

    private static IEnumerable<string> Closest(FixContext c, string name)
    {
        ProgramAnalysis a = c.Analysis;
        // Listeners are left out: they are never referenced (RP020).
        IEnumerable<string> names = a.Variables.Keys.Concat(a.Helpers.Keys).Concat(a.DataTypes.Select(d => d.Name))
            .Concat(BuiltinNames.Variables.Keys.Where(k => k != BuiltinNames.Entities)).Concat(BuiltinNames.EntityFunctions)
            .Concat(BuiltinNames.ChaosFunctions).Concat(BuiltinNames.DrawingFunctions).Append(BuiltinNames.Previous)
            .Distinct(StringComparer.Ordinal);
        return names.Select(n => (Name: n, Distance: Distance(name, n)))
            .Where(x => x.Distance is > 0 and <= MaxDistance)
            .OrderBy(x => x.Distance).ThenBy(x => x.Name, StringComparer.Ordinal)
            .Take(MaxSuggestions)
            .Select(x => x.Name);
    }

    /// <summary>Levenshtein distance (case-sensitive: a case difference costs one edit).</summary>
    internal static int Distance(string a, string b)
    {
        int[,] d = new int[a.Length + 1, b.Length + 1];
        for (int i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (int j = 0; j <= b.Length; j++) d[0, j] = j;
        for (int i = 1; i <= a.Length; i++)
            for (int j = 1; j <= b.Length; j++)
                d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
        return d[a.Length, b.Length];
    }
}
