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
        Snapshot snap = Take(request);
        int position = snap.ToDocument(request.Line, request.Column);
        SyntaxNode root = (await snap.Document.GetSyntaxRootAsync(ct))!;
        SemanticModel model = (await snap.Document.GetSemanticModelAsync(ct))!;
        List<string> contents = new List<string>();
        LangRange? range = null;

        QuickInfoService? service = QuickInfoService.GetService(snap.Document);
        if (service is not null && await service.GetQuickInfoAsync(snap.Document, position, ct) is { } info)
        {
            range = snap.ToRange(info.Span);
            QuickInfoSection? description = info.Sections.FirstOrDefault(s => s.Kind == QuickInfoSectionKinds.Description);
            if (description is not null) contents.Add(Markdown.Code(snap.Mangler.Unmangle(description.Text)));
            foreach (QuickInfoSection? section in info.Sections.Where(s => s.Kind != QuickInfoSectionKinds.Description && s.Text.Trim().Length > 0))
                contents.Add(Markdown.Escape(snap.Mangler.Unmangle(section.Text.Trim())));
        }

        SyntaxToken token = RippleSymbols.IdentifierAt(root, position);
        if (token.IsKind(SyntaxKind.IdentifierToken) && RippleSection(snap, model, token, ct) is { } ripple)
        {
            contents.Add(ripple);
            range ??= snap.ToRange(token.Span);
        }
        return contents.Count == 0 ? null : new HoverResult(contents, range);
    }

    private string? RippleSection(Snapshot snap, SemanticModel model, SyntaxToken token, CancellationToken ct)
    {
        ProgramAnalysis analysis = snap.DiskAnalysis;
        ProgramGraph graph = analysis.Graph;
        ILiveInfo? live = _context.Live;
        ISymbol? symbol = RippleSymbols.SymbolAt(model, token, ct);

        // Previous(X) is X now (TRIGGERS_SPEC 3.4).
        InvocationExpressionSyntax? invocation = token.Parent?.AncestorsAndSelf().OfType<InvocationExpressionSyntax>().FirstOrDefault(i =>
            i.Expression is IdentifierNameSyntax { Identifier.Text: BuiltinNames.Previous });
        if (invocation is not null && token.Parent == invocation.Expression)
            return "**Previous(…)** is no longer needed: every read already sees the value at the start of the instant (RP031).";

        // A reaction or a definition part under its internal name: the reaction, or the variable it defines.
        if (symbol is not null && Mangler.IsMangled(symbol.Name))
        {
            if (symbol is IMethodSymbol { ReturnsVoid: true })
                return ReactionIn(snap, analysis) is { } reaction ? ReactionSection(reaction, graph, live) : null;
            string original = snap.Mangler.Unmangle(symbol.Name);
            symbol = symbol.ContainingType?.GetMembers(original).OfType<IFieldSymbol>().FirstOrDefault() ?? (ISymbol?)null;
            if (symbol is null && original == BuiltinNames.Screen) return VariableSection(BuiltinNames.Screen, "builtin", "DrawList", analysis, live);
        }

        // A trigger parameter: what makes the reaction run.
        if (symbol is IParameterSymbol { RefKind: RefKind.None, ContainingSymbol: IMethodSymbol { ReturnsVoid: true } } parameter
            && ReactionIn(snap, analysis) is { } triggered
            && triggered.Triggers.FirstOrDefault(t => t.Variable == parameter.Name) is { } trigger)
        {
            StringBuilder sb = new StringBuilder($"**trigger** · {TriggerText(trigger)}");
            if (trigger.IsComponent) sb.Append(", once per entity it happens to");
            if (live is not null)
            {
                double? rate = trigger.Mode == TriggerMode.OnSet ? live.WritesPerSecond(trigger.Variable) : live.ChangesPerSecond(trigger.Variable);
                if (rate is { } r) sb.Append($" · {Rate(r)} {(trigger.Mode == TriggerMode.OnSet ? "writes" : "changes")}/s");
                AppendPaused(sb, live);
            }
            return sb.ToString();
        }

        // A named reaction (D101).
        if (symbol is IMethodSymbol { ReturnsVoid: true } named && RippleSymbols.IsProgramClass(named.ContainingType)
            && analysis.Listeners.TryGetValue(named.Name, out ListenerDecl? reactionByName))
            return ReactionSection(reactionByName, graph, live);

        if (RippleSymbols.VariableKind(symbol) is { } kind)
            return VariableSection(symbol!.Name, kind, RippleSymbols.ValueType(symbol), analysis, live);

        if (symbol is IMethodSymbol method && RippleSymbols.IsProgramClass(method.ContainingType) && analysis.Helpers.ContainsKey(method.Name))
        {
            IEnumerable<string> callers = analysis.Listeners.Values.Where(l => l.Calls.Contains(method.Name)).Select(l => l.Name)
                .Concat(analysis.Definitions.Values.Where(d => d.Parts.Any(p => p.Calls.Contains(method.Name))).Select(d => d.Variable))
                .Concat(analysis.Helpers.Values.Where(h => h.Calls.Contains(method.Name)).Select(h => h.Name));
            return $"**helper** (pure) · called by: {Markdown.Links(callers, n => analysis.Graph.Node(n)?.Label)}";
        }
        return null;
    }

    /// <summary>The reaction declared in the snapshot's fragment (from the disk analysis, or the buffer's if it is new).</summary>
    private ListenerDecl? ReactionIn(Snapshot snap, ProgramAnalysis disk) =>
        disk.ReactionIn(snap.Fragment) is { } onDisk && snap.DiskTexts.GetValueOrDefault(snap.Fragment) == snap.Text
            ? onDisk
            : AnalyzeBuffer(snap.Fragment, snap.Text).ReactionIn(snap.Fragment) ?? disk.ReactionIn(snap.Fragment);

    private static string ReactionSection(ListenerDecl reaction, ProgramGraph graph, ILiveInfo? live)
    {
        List<string> order = graph.Order.ToList();
        string title = reaction.Name.Contains(' ') ? Markdown.Escape(reaction.Label) : $"**{Markdown.Escape(reaction.Name)}** · {Markdown.Escape(reaction.Label)}";
        StringBuilder sb = new StringBuilder($"**reaction** · {title}");
        int position = order.IndexOf(reaction.Name);
        if (position >= 0) sb.Append($" · runs {Ordinal(position + 1)} of {order.Count}");
        if (reaction.Triggers.Count > 0)
        {
            string text = TriggerText(reaction.Triggers[0]);
            sb.Append("\n\n" + char.ToUpperInvariant(text[0]) + text[1..]);
            if (reaction.Kind == ListenerKind.PerEntity) sb.Append($", for every entity with {string.Join(", ", reaction.Params.Select(p => p.Component))}");
        }
        sb.Append($"\n\nreads: {Markdown.Links(reaction.Reads)} · writes: {Markdown.Links(reaction.Writes)}");
        if (live?.Listener(reaction.Name) is { } stats)
        {
            sb.Append($"\n\n{Rate(stats.RunsPerSecond)} runs/s · {stats.AverageMs.ToString("0.###", CultureInfo.InvariantCulture)} ms on average");
            if (stats.EntitiesLastFrame is { } entities) sb.Append($" · {entities} entit{(entities == 1 ? "y" : "ies")} last frame");
        }
        if (live is not null) AppendPaused(sb, live);
        return sb.ToString();
    }

    private static string VariableSection(string name, string kind, string type, ProgramAnalysis analysis, ILiveInfo? live)
    {
        ProgramGraph graph = analysis.Graph;
        GraphNode? node = graph.Node(name);
        // A named reaction shows its name; an unnamed one ("void On", named by its key) shows its label (D101).
        string? Label(string id) => id.Contains(' ') && graph.Node(id)?.Label is { Length: > 0 } label ? label : null;
        StringBuilder sb = new StringBuilder();
        List<string> writers = graph.Edges.Where(e => e.To == name && e.Kind is EdgeKinds.Write or EdgeKinds.SpawnInit).Select(e => $"{Markdown.Link(e.From, Label(e.From))} ({(e.Kind == EdgeKinds.SpawnInit ? "sets new entities" : e.Mark ?? "set")})").ToList();
        List<string> onSet = graph.Edges.Where(e => e.From == name && EdgeKinds.IsTrigger(e.Kind) && e.Mark == "write").Select(e => e.To).ToList();
        List<string> onChange = graph.Edges.Where(e => e.From == name && EdgeKinds.IsTrigger(e.Kind) && e.Mark == "change").Select(e => e.To).ToList();
        List<string> defines = graph.Edges.Where(e => e.From == name && e.Kind == EdgeKinds.Defines).Select(e => e.To).ToList();
        List<string> readers = graph.Readers(name).ToList();
        DefinitionDecl? definition = analysis.Definitions.GetValueOrDefault(name);
        bool perEntity = kind == "component" || definition?.PerEntity == true;
        if (definition is not null)
        {
            sb.Append(perEntity ? $"**defined per entity** · `{type}`" : $"**defined** `{type}`");
            if (BuiltinNames.Screen == name) sb.Append(", drawn by the world");
        }
        else switch (kind)
        {
            case "global":
                sb.Append($"**global** `{type}`");
                break;
            case "component":
                sb.Append($"**component** of `{type}`");
                break;
            default:
                sb.Append(BuiltinNames.Inputs.ContainsKey(name) ? $"**world input** `{type}`, written by the world" : $"**world output** `{type}`, read by the world");
                break;
        }
        if (live is not null)
        {
            if (perEntity && live.EntityCount(name) is { } count) sb.Append($" · {count} entit{(count == 1 ? "y" : "ies")}");
            else if (!perEntity && name != BuiltinNames.Screen && live.ValueJson(name) is { } value) sb.Append($" · value `{Short(value)}`");
            if (live.WritesPerSecond(name) is { } writes && definition is null) sb.Append($" · {Rate(writes)} writes/s");
            if (live.ChangesPerSecond(name) is { } changes) sb.Append($" · {Rate(changes)} changes/s");
        }
        if (definition is not null)
        {
            // Additive parts are summed in key order; each is listed with the entities it is computed for.
            List<string> parts = definition.Parts.Select(p => p.Key.Length == 0 ? Markdown.Link(p.Fragment) : $"{Markdown.Link(p.Fragment)} (per {string.Join(", ", p.Key.Split(' '))})").ToList();
            sb.Append(definition.Additive ? $"\n\nthe sum of {parts.Count} part{(parts.Count == 1 ? "" : "s")}: {string.Join(", ", parts)}" : $"\n\ndefined in: {string.Join(", ", parts)}");
            List<string> from = definition.Reads.Where(r => r != name).ToList();
            if (from.Count > 0) sb.Append($"\n\nfrom: {Markdown.Links(from)}");
        }
        if (writers.Count > 0) sb.Append($"\n\nwritten by: {string.Join(", ", writers)}");
        if (onSet.Count > 0) sb.Append($"\n\nruns on every write: {Markdown.Links(onSet, Label)}");
        if (onChange.Count > 0) sb.Append($"\n\nruns when it changes: {Markdown.Links(onChange, Label)}");
        if (defines.Count > 0) sb.Append($"\n\ndefines: {Markdown.Links(defines)}");
        if (readers.Count > 0) sb.Append($"\n\nread by: {Markdown.Links(readers, Label)}");
        if (node?.Conflict == true)
            sb.Append($"\n\n⚠ set by more than one reaction, and its settled value is used: the last setter in schedule order wins (RP029).");
        if (live is not null) AppendPaused(sb, live);
        return sb.ToString();
    }

    /// <summary>When a trigger runs its reaction (REACTIONS_SPEC 4.4, 6).</summary>
    private static string TriggerText(TriggerDecl t)
    {
        string when = t.Mode == TriggerMode.OnSet ? $"on every write to {t.Variable}" : $"when {t.Variable} changes";
        return t.Next ? $"runs at the start of the next frame {when}" : $"runs {when}";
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
