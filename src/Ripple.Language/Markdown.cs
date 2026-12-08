using System.Collections.Immutable;
using System.Text;
using System.Xml.Linq;
using Microsoft.CodeAnalysis;

namespace Ripple.Language;

internal static class Markdown
{
    /// <summary>Roslyn's tagged text as markdown: the first line (the signature) as C# code, the rest as prose.</summary>
    public static string FromTaggedText(ImmutableArray<TaggedText> parts)
    {
        List<string> lines = new List<string>();
        StringBuilder current = new StringBuilder();
        foreach (TaggedText part in parts)
        {
            if (part.Tag == TextTags.LineBreak)
            {
                lines.Add(current.ToString());
                current.Clear();
            }
            else current.Append(part.Text);
        }
        lines.Add(current.ToString());
        int first = lines.FindIndex(l => l.Trim().Length > 0);
        if (first < 0) return "";
        StringBuilder sb = new StringBuilder();
        sb.Append(Code(lines[first]));
        string rest = string.Join("\n", lines.Skip(first + 1)).Trim();
        if (rest.Length > 0) sb.Append("\n\n").Append(Escape(rest));
        return sb.ToString();
    }

    public static string Code(string code) => $"```csharp\n{code.Trim()}\n```";

    public static string Escape(string text) =>
        text.Replace("\\", "\\\\").Replace("*", "\\*").Replace("_", "\\_").Replace("<", "&lt;").Replace(">", "&gt;");

    /// <summary>
    /// A link to a program declaration; the editor opens <c>ripple:/Name.cs</c> links in the code panel. A reaction's
    /// fragment is named after its key (with spaces); <paramref name="text"/> shows its label instead.
    /// </summary>
    public static string Link(string name, string? text = null) => $"[{Escape(text ?? name)}](ripple:/{Uri.EscapeDataString(name)}.cs)";

    public static string Links(IEnumerable<string> names, Func<string, string?>? label = null)
    {
        List<string> list = names.Distinct().OrderBy(n => n, StringComparer.Ordinal).Select(n => Link(n, label?.Invoke(n))).ToList();
        return list.Count == 0 ? "none" : string.Join(", ", list);
    }

    /// <summary>The summary and parameter docs of a symbol's XML documentation comment.</summary>
    public static (string Summary, IReadOnlyDictionary<string, string> Parameters) Documentation(ISymbol symbol)
    {
        string? xml = symbol.GetDocumentationCommentXml(expandIncludes: false);
        if (string.IsNullOrWhiteSpace(xml)) return ("", new Dictionary<string, string>());
        try
        {
            XElement doc = XElement.Parse(xml.Trim().StartsWith("<member", StringComparison.Ordinal) ? xml : $"<member>{xml}</member>");
            string summary = Collapse(doc.Element("summary"));
            Dictionary<string, string> parameters = doc.Elements("param")
                .Where(p => p.Attribute("name") is not null)
                .ToDictionary(p => p.Attribute("name")!.Value, Collapse, StringComparer.Ordinal);
            return (summary, parameters);
        }
        catch (System.Xml.XmlException)
        {
            return ("", new Dictionary<string, string>());
        }
    }

    private static string Collapse(XElement? element)
    {
        if (element is null) return "";
        StringBuilder sb = new StringBuilder();
        foreach (XNode node in element.Nodes())
        {
            sb.Append(node switch
            {
                XText t => t.Value,
                XElement { Name.LocalName: "c" or "code" } c => $"`{c.Value}`",
                XElement { Name.LocalName: "see" or "seealso" } see => $"`{ShortRef(see.Attribute("cref")?.Value ?? see.Attribute("langword")?.Value ?? see.Value)}`",
                XElement { Name.LocalName: "paramref" or "typeparamref" } r => $"`{r.Attribute("name")?.Value}`",
                XElement e => e.Value,
                _ => "",
            });
        }
        return string.Join(" ", sb.ToString().Split((char[])[' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries));
    }

    private static string ShortRef(string cref)
    {
        string name = cref.Contains(':') ? cref[(cref.IndexOf(':') + 1)..] : cref;
        name = name.Split('(')[0];
        return name.Contains('.') ? name[(name.LastIndexOf('.') + 1)..] : name;
    }
}
