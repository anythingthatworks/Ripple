using Microsoft.CodeAnalysis.Text;
using Ripple.Core;

namespace Ripple.Language.Fixes;

/// <summary>
/// RP047: <b>Write the type</b> in place of a <c>var</c> (preferred), or of every <c>var</c> in the fragment.
/// </summary>
internal sealed class ExplicitTypeFix : ICodeFix
{
    private const string One = "rp047-type:";
    private const string All = "rp047-all";

    public IEnumerable<CodeActionDto> Offer(FixContext c)
    {
        if (!c.Diagnostics.Any(d => d.Code == Codes.ImplicitType)) yield break;
        List<ExplicitTypes.Site> sites = Sites(c).ToList();
        foreach (ExplicitTypes.Site? site in sites.Where(s => s.Keyword.IntersectsWith(c.Span) || s.Keyword.Start == c.Span.Start))
            yield return new CodeActionDto($"{One}{site.Keyword.Start}", $"Write '{site.Replacement}'", "quickfix", Codes.ImplicitType, true);
        if (sites.Count > 1)
            yield return new CodeActionDto(All, $"Write the type of every 'var' in this fragment ({sites.Count})", "quickfix", Codes.ImplicitType, false);
    }

    public Task<CodeActionResult?> ApplyAsync(FixContext c, string id, string? argument, CancellationToken ct)
    {
        if (id == All) return Task.FromResult<CodeActionResult?>(c.Edit(Sites(c).Select(Edit)));
        if (!id.StartsWith(One, StringComparison.Ordinal)) return Task.FromResult<CodeActionResult?>(null);
        if (!int.TryParse(id[One.Length..], out int start)) return Task.FromResult<CodeActionResult?>(CodeActionResult.Fail("Malformed action."));
        ExplicitTypes.Site? site = Sites(c).FirstOrDefault(s => s.Keyword.Start == start);
        return Task.FromResult<CodeActionResult?>(site is null ? CodeActionResult.Fail("That 'var' is no longer there.") : c.Edit([Edit(site)]));
    }

    /// <summary>The nameable sites, in fragment offsets.</summary>
    private static IEnumerable<ExplicitTypes.Site> Sites(FixContext c) =>
        ExplicitTypes.Find(c.Root, c.Model)
            .Where(s => s.Replacement is not null && s.Span.Start >= LanguageService.Prefix)
            .Select(s => s with
            {
                Span = new TextSpan(s.Span.Start - LanguageService.Prefix, s.Span.Length),
                Keyword = new TextSpan(s.Keyword.Start - LanguageService.Prefix, s.Keyword.Length),
            });

    private static (TextSpan, string) Edit(ExplicitTypes.Site site) => (site.Span, site.Replacement!);
}
