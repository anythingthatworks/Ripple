using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Ripple.Core;

namespace Ripple.Language.Fixes;

/// <summary>
/// RP002 several declarations: <b>Move Name to its own fragment</b>, one action per extra declaration. The declaration
/// named after the fragment stays (or the first one, if none is); the moved one becomes <c>Name.cs</c>.
/// </summary>
internal sealed class MoveDeclarationFix : ICodeFix
{
    private const string Prefix = "rp002-move:";

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        if (!c.Diagnostics.Any(d => d.Code == Codes.OneDeclarationPerFile)) yield break;
        foreach ((string? name, MemberDeclarationSyntax _) in Extra(c))
            if (!c.FragmentExists(name))
                yield return new CodeActionDto(Prefix + name, $"Move {name} to its own fragment", "quickfix", Codes.OneDeclarationPerFile, false);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (!id.StartsWith(Prefix, StringComparison.Ordinal)) return Task.FromResult<CodeActionResult?>(null);
        string name = id[Prefix.Length..];
        MemberDeclarationSyntax? member = Extra(c).FirstOrDefault(m => m.Name == name).Member;
        if (member is null) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail($"{name} is no longer an extra declaration here."));
        if (c.FragmentExists(name)) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail($"A fragment named {name} already exists."));

        // The member's full span can reach into the wrapper (its #line directives), so clamp it to the fragment.
        int start = Math.Max(0, member.FullSpan.Start - LanguageService.Prefix);
        int end = Math.Min(c.Text.Length, member.FullSpan.End - LanguageService.Prefix);
        TextSpan span = Microsoft.CodeAnalysis.Text.TextSpan.FromBounds(start, end);
        string moved = c.Text[start..end].TrimStart('\r', '\n').TrimEnd() + "\n";
        string remaining = FixContext.Apply(c.Text, [(span, "")]).Trim('\r', '\n') + "\n";
        return Task.FromResult<CodeActionResult?>(FixContext.Files([
            new FileOp(FileOp.Write, c.Fragment, remaining),
            new FileOp(FileOp.Write, name, moved),
        ]));
    }

    private static IEnumerable<(string Name, MemberDeclarationSyntax Member)> Extra(FixContext c)
    {
        ClassDeclarationSyntax? wrapper = c.Root.ChildNodes().OfType<ClassDeclarationSyntax>().FirstOrDefault();
        if (wrapper is null || wrapper.Members.Count < 2) return [];
        List<(string? Name, MemberDeclarationSyntax Member)> named = wrapper.Members.Select(m => (Name: NameOf(m), Member: m)).Where(m => m.Name is not null).ToList();
        MemberDeclarationSyntax keep = named.FirstOrDefault(m => m.Name == c.Fragment).Member ?? wrapper.Members[0];
        return named.Where(m => m.Member != keep).Select(m => (m.Name!, m.Member));
    }

    private static string? NameOf(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax m => m.Identifier.Text,
        BaseTypeDeclarationSyntax t => t.Identifier.Text,
        FieldDeclarationSyntax f when f.Declaration.Variables.Count == 1 => f.Declaration.Variables[0].Identifier.Text,
        DelegateDeclarationSyntax d => d.Identifier.Text,
        _ => null,
    };
}
