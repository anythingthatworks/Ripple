using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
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

    private const string RenameToKey = "rp003-rename-to-key";

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        if (!c.Diagnostics.Any(d => d.Code == Codes.FileNameMismatch)) yield break;
        // Reactions and definition parts are named by the toolchain, after their key (REACTIONS_SPEC 10).
        if (KeyName(c) is { } key)
        {
            if (!c.FragmentExists(key)) yield return new CodeActionDto(RenameToKey, $"Rename file to {key}.cs", "quickfix", Codes.FileNameMismatch, true);
            yield break;
        }
        if (Declared(c) is not { } declared) yield break;
        yield return new CodeActionDto(RenameDeclaration, $"Rename declaration to {c.Fragment}", "quickfix", Codes.FileNameMismatch, true);
        if (!c.FragmentExists(declared.Identifier.Text))
            yield return new CodeActionDto(RenameFile, $"Rename file to {declared.Identifier.Text}.cs", "quickfix", Codes.FileNameMismatch, false);
    }

    public async Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (id == RenameToKey)
        {
            if (KeyName(c) is not { } key) return CodeActionResult.Fail("The file is already named after its key.");
            if (c.FragmentExists(key)) return CodeActionResult.Fail($"A fragment named {key} already exists.");
            return FixContext.Files([new FileOp(FileOp.Write, key, c.Text), new FileOp(FileOp.Delete, c.Fragment)]);
        }
        if (id is not (RenameDeclaration or RenameFile)) return null;
        if (Declared(c) is not { } declared) return CodeActionResult.Fail("The declaration's name already matches the file.");
        string name = declared.Identifier.Text;

        if (id == RenameFile)
        {
            if (c.FragmentExists(name)) return CodeActionResult.Fail($"A fragment named {name} already exists.");
            return FixContext.Files([new FileOp(FileOp.Write, name, c.Text), new FileOp(FileOp.Delete, c.Fragment)]);
        }

        LinePosition position = c.FragmentText.Lines.GetLinePosition(declared.Identifier.SpanStart - LanguageService.Prefix);
        LangRequest request = new LangRequest(c.Fragment, c.Text, 0, position.Line + 1, position.Character + 1);
        RenameResult rename = await c.Service.RenameAsync(request, c.Fragment, allow: c.Fragment, ct);
        if (rename.Error is not null) return CodeActionResult.Fail(rename.Error);
        List<FileOp> ops = rename.NewTexts.Select(t => new FileOp(FileOp.Write, t.Key, t.Value)).ToList();
        if (!rename.NewTexts.ContainsKey(c.Fragment)) ops.Add(new FileOp(FileOp.Write, c.Fragment, c.Text));
        return FixContext.Files(ops, rename.StateRenames);
    }

    /// <summary>The name a reaction or definition part's file must have, when it is one and the file is named otherwise.</summary>
    private static string? KeyName(FixContext c)
    {
        MemberDeclarationSyntax? member = RippleSymbols.TopMember(c.Root, LanguageService.Prefix);
        string? identifier = member switch { MethodDeclarationSyntax m => m.Identifier.Text, PropertyDeclarationSyntax p => p.Identifier.Text, _ => null };
        if (identifier is null || !Mangler.IsMangled(identifier)) return null;
        return c.Analysis.ExpectedFragmentNames.TryGetValue(c.Fragment, out string? expected) && expected != c.Fragment ? expected : null;
    }

    /// <summary>The declaration's name token, when it differs from the fragment's name.</summary>
    private static DeclaredName? Declared(FixContext c)
    {
        MemberDeclarationSyntax? member = RippleSymbols.TopMember(c.Root, LanguageService.Prefix);
        Microsoft.CodeAnalysis.SyntaxToken identifier = member switch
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
