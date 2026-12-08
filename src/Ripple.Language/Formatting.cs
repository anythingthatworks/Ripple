using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Formatting;
using Microsoft.CodeAnalysis.Text;

namespace Ripple.Language;

public sealed partial class LanguageService
{
    private const string Indent = "    ";

    /// <summary>
    /// Formats the fragment with Roslyn's formatter (C11), on the fragment's span only. Inside the analyzer's wrapper the
    /// formatter indents the declaration one level as a class member; fragments are written at the left margin, so that
    /// level is taken off again (never inside a multi-line string). Returns one edit, or none when nothing changes.
    /// </summary>
    public async Task<IReadOnlyList<FragmentEdit>> FormatAsync(LangRequest request, CancellationToken ct = default)
    {
        string formatted = await FormatTextAsync(request, ct);
        if (formatted == request.Text) return [];
        SourceText text = SourceText.From(request.Text);
        LinePosition end = text.Lines.Count == 0 ? new LinePosition(0, 0) : text.Lines.GetLinePosition(text.Length);
        return [new FragmentEdit(request.Fragment, new LangRange(1, 1, end.Line + 1, end.Character + 1), formatted)];
    }

    internal async Task<string> FormatTextAsync(LangRequest request, CancellationToken ct = default)
    {
        Snapshot snap = Take(request);
        Document document = await Formatter.FormatAsync(snap.Document, snap.FragmentSpan, cancellationToken: ct);
        SyntaxNode root = (await document.GetSyntaxRootAsync(ct))!;
        SourceText text = await document.GetTextAsync(ct);
        string whole = text.ToString();
        if (!whole.StartsWith(Wrapper().Prefix, StringComparison.Ordinal) || !whole.EndsWith(Wrapper().Suffix, StringComparison.Ordinal))
            return request.Text; // the formatter touched the wrapper: leave the fragment as it is

        int start = Prefix;
        int end = whole.Length - Wrapper().Suffix.Length;
        StringBuilder sb = new StringBuilder();
        foreach (TextLine line in text.Lines)
        {
            if (line.End < start || line.Start > end) continue;
            int lineStart = Math.Max(line.Start, start);
            int lineEnd = Math.Min(line.EndIncludingLineBreak, end);
            string content = whole[lineStart..lineEnd];
            bool insideString = root.FindToken(lineStart) is var token && token.Span.Start < lineStart && token.Span.End > lineStart
                               && (token.IsKind(SyntaxKind.StringLiteralToken) || token.IsKind(SyntaxKind.MultiLineRawStringLiteralToken)
                                   || token.IsKind(SyntaxKind.InterpolatedStringTextToken));
            if (!insideString && content.StartsWith(Indent, StringComparison.Ordinal)) content = content[Indent.Length..];
            sb.Append(content);
        }
        // Roslyn writes Environment.NewLine where it changes lines; keep the fragment's own line endings.
        string result = snap.Mangler.Unmangle(sb.ToString()).Replace("\r\n", "\n");
        if (request.Text.Contains("\r\n", StringComparison.Ordinal)) result = result.Replace("\n", "\r\n");
        // Keep the fragment's own ending: a trailing newline only if it had one.
        if (!request.Text.EndsWith('\n') && result.EndsWith('\n')) result = result.TrimEnd('\r', '\n');
        return result;
    }

    private static (string Prefix, string Suffix) Wrapper() => (Core.Analyzer.WrapperPrefix, Core.Analyzer.WrapperSuffix);
}
