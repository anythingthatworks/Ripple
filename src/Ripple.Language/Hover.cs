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

        // Previous(X) is X now (TRIGGERS_SPEC 3.4).
        var invocation = token.Parent?.AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault(i =>
            i.Expression is IdentifierNameSyntax { Identifier.Text: BuiltinNames.Previous });
        if (invocation is not null && token.Parent == invocation.Expression)
            return "**Previous(…)** is no longer needed: every read already sees the value at the start of the instant (RP031).";

        // A trigger parameter: what makes the function run.
        if (symbol is IParameterSymbol { RefKind: RefKind.None, ContainingSymbol: IMethodSymbol owner } parameter
            && analysis.Listeners.TryGetValue(owner.Name, out var triggered)
            && triggered.Triggers.FirstOrDefault(t => t.Variable == parameter.Name) is { } trigger)
        {
            var sb = new StringBuilder($"**trigger** · {TriggerText(trigger)}");
            if (trigger.Deferred) sb.Append(" · deferred to the next frame (it breaks a feedback loop)");
            if (live is not null)
            {
                var rate = trigger.Mode == TriggerMode.OnSet ? live.WritesPerSecond(trigger.Variable) : live.ChangesPerSecond(trigger.Variable);
                if (rate is { } r) sb.Append($" · {Rate(r)} {(trigger.Mode == TriggerMode.OnSet ? "writes" : "changes")}/s");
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
            var writers = graph.Edges.Where(e => e.To == name && e.Kind == EdgeKinds.Write).Select(e => $"{Markdown.Link(e.From)} ({e.Mark ?? "set"})").ToList();
            var onSet = graph.Edges.Where(e => e.From == name && e.Kind == EdgeKinds.OnSet).Select(e => e.To).ToList();
            var onChange = graph.Edges.Where(e => e.From == name && e.Kind == EdgeKinds.OnChange).Select(e => e.To).ToList();
            var readers = graph.Readers(name).ToList();
            switch (kind)
            {
                case "global":
                    sb.Append($"**global** `{type}`");
                    if (live is not null) sb.Append($" · value `{Short(live.ValueJson(name))}`");
                    break;
                case "component":
                    sb.Append($"**component** of `{type}`");
                    if (live?.EntityCount(name) is { } count) sb.Append($" · {count} entit{(count == 1 ? "y" : "ies")}");
                    break;
                default:
                    sb.Append(BuiltinNames.Inputs.ContainsKey(name) ? $"**world input** `{type}`, written by the world" : $"**world output** `{type}`, read by the world");
                    if (live?.ValueJson(name) is { } value) sb.Append($" · value `{Short(value)}`");
                    break;
            }
            if (live is not null)
            {
                if (live.WritesPerSecond(name) is { } writes) sb.Append($" · {Rate(writes)} writes/s");
                if (live.ChangesPerSecond(name) is { } changes) sb.Append($" · {Rate(changes)} changes/s");
            }
            if (writers.Count > 0) sb.Append($"\n\nwritten by: {string.Join(", ", writers)}");
            if (onSet.Count > 0) sb.Append($"\n\nruns on every write: {Markdown.Links(onSet)}");
            if (onChange.Count > 0) sb.Append($"\n\nruns when it changes: {Markdown.Links(onChange)}");
            if (readers.Count > 0) sb.Append($"\n\nread by: {Markdown.Links(readers)}");
            if (node?.Conflict == true)
                sb.Append($"\n\n⚠ set by more than one function, and its settled value is used: the last setter in schedule order wins (RP029).");
            // The why chain, asked at the frame on screen.
            if (live is not null && name is not ("Time" or "DeltaTime" or "FrameCount" or "RunSeed"))
                sb.Append($"\n\n[Why is it this value?](ripple:/why/{name})");
            if (live is not null) AppendPaused(sb, live);
            return sb.ToString();
        }

        if (symbol is IMethodSymbol method && RippleSymbols.IsProgramClass(method.ContainingType))
        {
            if (analysis.Listeners.TryGetValue(method.Name, out var function))
            {
                var order = graph.Order.ToList();
                var sb = new StringBuilder($"**{(function.Kind == ListenerKind.PerEntity ? "per-entity function" : "function")}**");
                var position = order.IndexOf(method.Name);
                if (position >= 0) sb.Append($" · runs {Ordinal(position + 1)} of {order.Count}");
                if (function.Triggers.Count > 0)
                    sb.Append("\n\n" + char.ToUpperInvariant(TriggerText(function.Triggers[0])[0]) + TriggerText(function.Triggers[0])[1..] +
                              string.Concat(function.Triggers.Skip(1).Select(t => $", or when {t.Variable} changes")));
                sb.Append($"\n\nreads: {Markdown.Links(function.Reads)} · writes: {Markdown.Links(function.Writes.Select(w => w))}");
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
                var callers = analysis.Listeners.Values.Where(l => l.Calls.Contains(method.Name)).Select(l => l.Name)
                    .Concat(analysis.Helpers.Values.Where(h => h.Calls.Contains(method.Name)).Select(h => h.Name));
                return $"**helper** (pure) · called by: {Markdown.Links(callers)}";
            }
        }
        return null;
    }

    private static string TriggerText(TriggerDecl t) =>
        t.Mode == TriggerMode.OnSet ? $"runs on every write to {t.Variable}" : $"runs when {t.Variable} changes";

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
