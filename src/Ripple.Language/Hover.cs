using System.Globalization;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.QuickInfo;
using Ripple.Builtins;
using Ripple.Core;

namespace Ripple.Language;

public sealed partial class LanguageService
{
    private const int MaxValueLength = 120;

    /// <summary>Roslyn's quick info (type, signature, documentation), then a Ripple section with live state for program declarations (C5).</summary>
    public async Task<HoverResult?> HoverAsync(LangRequest request, CancellationToken ct = default)
    {
        var snap = Take(request);
        var position = snap.ToDocument(request.Line, request.Column);
        var root = (await snap.Document.GetSyntaxRootAsync(ct))!;
        var model = (await snap.Document.GetSemanticModelAsync(ct))!;
        var contents = new List<string>();
        LangRange? range = null;

        var service = QuickInfoService.GetService(snap.Document);
        if (service is not null && await service.GetQuickInfoAsync(snap.Document, position, ct) is { } info)
        {
            range = snap.ToRange(info.Span);
            var description = info.Sections.FirstOrDefault(s => s.Kind == QuickInfoSectionKinds.Description);
            if (description is not null) contents.Add(Markdown.Code(description.Text));
            foreach (var section in info.Sections.Where(s => s.Kind != QuickInfoSectionKinds.Description && s.Text.Trim().Length > 0))
                contents.Add(Markdown.Escape(section.Text.Trim()));
        }

        var token = RippleSymbols.IdentifierAt(root, position);
        if (token.IsKind(SyntaxKind.IdentifierToken) && RippleSection(snap, model, token, ct) is { } ripple)
        {
            contents.Add(ripple);
            range ??= snap.ToRange(token.Span);
        }
        return contents.Count == 0 ? null : new HoverResult(contents, range);
    }

    private string? RippleSection(Snapshot snap, SemanticModel model, SyntaxToken token, CancellationToken ct)
    {
        var analysis = snap.DiskAnalysis;
        var graph = analysis.Graph;
        var live = _context.Live;
        var symbol = RippleSymbols.SymbolAt(model, token, ct);

        // Previous(X): X's value last frame next to its current one.
        var invocation = token.Parent?.AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault(i =>
            i.Expression is IdentifierNameSyntax { Identifier.Text: BuiltinNames.Previous });
        if (invocation is not null && invocation.ArgumentList.Arguments.FirstOrDefault()?.Expression is IdentifierNameSyntax argument
            && (token.Parent == invocation.Expression || token.Parent == argument))
        {
            var name = argument.Identifier.Text;
            var sb = new StringBuilder($"**Previous({name})**: the value at the end of the last frame. Reading it adds no ordering edge.");
            if (live is not null)
            {
                sb.Append($"\n\nlast frame `{Short(live.PreviousValueJson(name))}` · now `{Short(live.ValueJson(name))}`");
                AppendPaused(sb, live);
            }
            return sb.ToString();
        }

        if (RippleSymbols.VariableKind(symbol) is { } kind)
        {
            var name = symbol!.Name;
            var type = RippleSymbols.ValueType(symbol);
            var node = graph.Node(name);
            var sb = new StringBuilder();
            var writers = graph.Writers(name).ToList();
            var readers = graph.Readers(name).Concat(graph.PreviousReaders(name)).ToList();
            switch (kind)
            {
                case "global":
                    sb.Append($"**global** `{type}`");
                    if (live is not null)
                    {
                        sb.Append($" · value `{Short(live.ValueJson(name))}`");
                        if (live.ChangesPerSecond(name) is { } rate) sb.Append($" · {Rate(rate)} changes/s");
                    }
                    sb.Append($"\n\nwriters: {Markdown.Links(writers)} · readers: {Markdown.Links(readers)}");
                    break;
                case "component":
                    sb.Append($"**component** of `{type}`");
                    if (live?.EntityCount(name) is { } count) sb.Append($" · {count} entit{(count == 1 ? "y" : "ies")}");
                    sb.Append($"\n\nwriters: {Markdown.Links(writers)} · readers: {Markdown.Links(readers)}");
                    break;
                case "event":
                    sb.Append($"**event** carrying `{type}`");
                    if (live?.EmitsPerSecond(name) is { } emits) sb.Append($" · {Rate(emits)} emits/s");
                    sb.Append($"\n\nemitted by: {Markdown.Links(writers)} · listened to by: {Markdown.Links(readers)}");
                    break;
                default:
                    sb.Append($"**built-in** `{type}`, set by the runtime");
                    if (live?.ValueJson(name) is { } value) sb.Append($" · value `{Short(value)}`");
                    sb.Append($"\n\nreaders: {Markdown.Links(readers)}");
                    break;
            }
            if (node?.MultiWriter == true)
                sb.Append($"\n\n⚠ written by {writers.Distinct().Count()} listeners (RP010): it is harder to see who owns it.");
            // The why chain (HISTORY_SPEC H6), asked at the frame on screen.
            if (live is not null && name is not ("Time" or "DeltaTime" or "FrameCount" or "RunSeed"))
                sb.Append($"\n\n[Why is it this value?](ripple:/why/{name})");
            if (live is not null) AppendPaused(sb, live);
            return sb.ToString();
        }

        if (symbol is IMethodSymbol method && RippleSymbols.IsProgramClass(method.ContainingType))
        {
            if (analysis.Listeners.TryGetValue(method.Name, out var listener))
            {
                var order = graph.Order.ToList();
                var sb = new StringBuilder($"**{(listener.Kind == ListenerKind.PerEntity ? "per-entity listener" : "listener")}**");
                if (listener.IsSink) sb.Append(" · sink (writes nothing, runs in the draw phase)");
                var position = order.IndexOf(method.Name);
                if (position >= 0) sb.Append($" · runs {Ordinal(position + 1)} of {order.Count}");
                sb.Append($"\n\nreads: {Markdown.Links(listener.Reads.Concat(listener.PreviousReads.Select(p => p)))} · writes: {Markdown.Links(listener.Writes)}");
                if (live?.Listener(method.Name) is { } stats)
                {
                    sb.Append($"\n\n{Rate(stats.RunsPerSecond)} runs/s · {stats.AverageMs.ToString("0.###", CultureInfo.InvariantCulture)} ms on average");
                    if (stats.EntitiesLastFrame is { } entities) sb.Append($" · {entities} entit{(entities == 1 ? "y" : "ies")} last frame");
                }
                if (live is not null) AppendPaused(sb, live);
                return sb.ToString();
            }
            if (analysis.Helpers.ContainsKey(method.Name))
            {
                var callers = graph.Edges.Where(e => e.Kind == EdgeKinds.Call && e.To == method.Name).Select(e => e.From);
                return $"**helper** (pure) · called by: {Markdown.Links(callers)}";
            }
        }
        return null;
    }

    private static void AppendPaused(StringBuilder sb, ILiveInfo live)
    {
        if (live.Paused) sb.Append($"\n\n_paused at frame {live.Frame}_");
    }

    private static string Short(string? json)
    {
        if (json is null) return "—";
        return json.Length <= MaxValueLength ? json : json[..(MaxValueLength - 1)] + "…";
    }

    private static string Rate(double rate) => rate.ToString(rate < 10 ? "0.#" : "0", CultureInfo.InvariantCulture);

    private static string Ordinal(int n) => n + (n % 100 is 11 or 12 or 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });
}
