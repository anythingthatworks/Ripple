using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Ripple.Core;

namespace Ripple.Language.Fixes;

/// <summary>RP017 reserved name: <b>Rename…</b>, which starts the editor's rename box on the declaration's name.</summary>
internal sealed class ReservedNameFix : ICodeFix
{
    private const string Id = "rp017-rename";

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        if (c.Diagnostics.Any(d => d.Code == Codes.ReservedName) && Position(c) is not null)
            yield return new CodeActionDto(Id, "Rename…", "quickfix", Codes.ReservedName, true);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (id != Id) return Task.FromResult<CodeActionResult?>(null);
        // The client runs its rename UI at this position (line:column of the declared name).
        CodeActionResult result = Position(c) is { } p
            ? new CodeActionResult([], [], new Dictionary<string, string>(), Command: $"rename:{p.Line}:{p.Column}")
            : CodeActionResult.Fail("There is no declaration to rename here.");
        return Task.FromResult<CodeActionResult?>(result);
    }

    private static (int Line, int Column)? Position(FixContext c)
    {
        SyntaxToken identifier = RippleSymbols.TopMember(c.Root, LanguageService.Prefix) switch
        {
            MethodDeclarationSyntax m => m.Identifier,
            BaseTypeDeclarationSyntax t => t.Identifier,
            FieldDeclarationSyntax f when f.Declaration.Variables.Count == 1 => f.Declaration.Variables[0].Identifier,
            _ => default,
        };
        if (identifier.Text.Length == 0) return null;
        LinePosition position = c.FragmentText.Lines.GetLinePosition(identifier.SpanStart - LanguageService.Prefix);
        return (position.Line + 1, position.Character + 1);
    }
}
