using Microsoft.CodeAnalysis.CSharp.Syntax;
using Ripple.Core;

namespace Ripple.Language.Fixes;

/// <summary>
/// RP003 file name mismatch: <b>Rename declaration to FileName</b> (a rename across the program), or <b>Rename file to
/// DeclName</b> (the fragment moves to the declaration's name). Both apply on the server.
/// </summary>
internal sealed class FileNameFix : ICodeFix
{
    private const string RenameDeclaration = "rp003-rename-declaration";
    private const string RenameFile = "rp003-rename-file";

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        if (!c.Diagnostics.Any(d => d.Code == Codes.FileNameMismatch) || Declared(c) is not { } declared) yield break;
        yield return new CodeActionDto(RenameDeclaration, $"Rename declaration to {c.Fragment}", "quickfix", Codes.FileNameMismatch, true);
        if (!c.FragmentExists(declared.Identifier.Text))
            yield return new CodeActionDto(RenameFile, $"Rename file to {declared.Identifier.Text}.cs", "quickfix", Codes.FileNameMismatch, false);
    }

    public async Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (id is not (RenameDeclaration or RenameFile)) return null;
        if (Declared(c) is not { } declared) return CodeActionResult.Fail("The declaration's name already matches the file.");
        var name = declared.Identifier.Text;

        if (id == RenameFile)
        {
            if (c.FragmentExists(name)) return CodeActionResult.Fail($"A fragment named {name} already exists.");
            return FixContext.Files([new FileOp(FileOp.Write, name, c.Text), new FileOp(FileOp.Delete, c.Fragment)]);
        }

        var position = c.FragmentText.Lines.GetLinePosition(declared.Identifier.SpanStart - LanguageService.Prefix);
        var request = new LangRequest(c.Fragment, c.Text, 0, position.Line + 1, position.Character + 1);
        var rename = await c.Service.RenameAsync(request, c.Fragment, allow: c.Fragment, ct);
        if (rename.Error is not null) return CodeActionResult.Fail(rename.Error);
        var ops = rename.NewTexts.Select(t => new FileOp(FileOp.Write, t.Key, t.Value)).ToList();
        if (!rename.NewTexts.ContainsKey(c.Fragment)) ops.Add(new FileOp(FileOp.Write, c.Fragment, c.Text));
        return FixContext.Files(ops, rename.StateRenames);
    }

    /// <summary>The declaration's name token, when it differs from the fragment's name.</summary>
    private static DeclaredName? Declared(FixContext c)
    {
        var member = RippleSymbols.TopMember(c.Root, LanguageService.Prefix);
        var identifier = member switch
        {
            MethodDeclarationSyntax m => m.Identifier,
            BaseTypeDeclarationSyntax t => t.Identifier,
            FieldDeclarationSyntax f when f.Declaration.Variables.Count == 1 => f.Declaration.Variables[0].Identifier,
            DelegateDeclarationSyntax d => d.Identifier,
            _ => default,
        };
        return identifier.Text is { Length: > 0 } text && text != c.Fragment ? new DeclaredName(identifier) : null;
    }

    private sealed record DeclaredName(Microsoft.CodeAnalysis.SyntaxToken Identifier);
}
