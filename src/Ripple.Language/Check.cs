using Ripple.Core;

namespace Ripple.Language;

public sealed partial class LanguageService
{
    /// <summary>
    /// Every diagnostic for the open fragment's buffer, any new ones it causes elsewhere, and what saving it would do to
    /// the graph (C6, C7). Runs the full Ripple analysis of the program with the buffer in place; touches nothing.
    /// </summary>
    public CheckResult Check(LangRequest request)
    {
        Model model = _model;
        ProgramAnalysis disk = model.Analysis;
        ProgramAnalysis analysis = AnalyzeBuffer(request.Fragment, request.Text);
        HashSet<RippleDiagnostic> diskDiagnostics = disk.Diagnostics.ToHashSet();

        List<RippleDiagnostic> mine = analysis.Diagnostics.Where(d => d.Fragment == request.Fragment).ToList();
        List<RippleDiagnostic> other = analysis.Diagnostics.Where(d => d.Fragment != request.Fragment && !diskDiagnostics.Contains(d)).ToList();
        bool unchanged = model.Texts.TryGetValue(request.Fragment, out string? onDisk) && onDisk == request.Text;
        GraphDelta delta = unchanged ? GraphDelta.Empty : Delta(disk, analysis, request.Fragment);

        List<ListenerSummary> listeners = analysis.Listeners.Values.Where(l => l.Fragment == request.Fragment)
            .Select(l => new ListenerSummary(l.Name, l.Syntax.Identifier.GetLocation().GetMappedLineSpan().StartLinePosition.Line + 1,
                l.Reads.Concat(l.Triggers.Select(t => t.Variable)).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList(),
                l.Writes.ToList()))
            .ToList();

        List<GlobalRead> reads = analysis.Listeners.Values.Where(l => l.Fragment == request.Fragment)
            .SelectMany(l => l.Sites)
            .Where(s => s.Kind == EdgeKinds.Read && s.Location.Fragment == request.Fragment
                        && analysis.Variables.TryGetValue(s.Target, out VariableDecl? v) && v.Kind == VariableKind.Global)
            .OrderBy(s => s.Location.Line).ThenBy(s => s.Location.Column)
            .DistinctBy(s => s.Target)
            .Select(s => new GlobalRead(s.Target, s.Location.Line, s.Location.Column, s.Location.Column + s.Target.Length))
            .ToList();

        return new CheckResult(mine, other, delta, listeners, reads);
    }

    private static readonly HashSet<string> DataEdges = [EdgeKinds.Read, EdgeKinds.Write, EdgeKinds.Trigger, EdgeKinds.Next, EdgeKinds.Defines];

    /// <summary>The current graph compared with the buffer's, limited to what the edit changes.</summary>
    internal static GraphDelta Delta(ProgramAnalysis before, ProgramAnalysis after, string fragment)
    {
        static HashSet<EdgeKey> Edges(ProgramGraph g) =>
            g.Edges.Where(e => DataEdges.Contains(e.Kind)).Select(e => new EdgeKey(e.From, e.To, e.Kind)).ToHashSet();

        HashSet<EdgeKey> old = Edges(before.Graph);
        HashSet<EdgeKey> now = Edges(after.Graph);
        List<EdgeKey> added = now.Except(old).OrderBy(e => e.From, StringComparer.Ordinal).ThenBy(e => e.To, StringComparer.Ordinal).ToList();
        List<EdgeKey> removed = old.Except(now).OrderBy(e => e.From, StringComparer.Ordinal).ThenBy(e => e.To, StringComparer.Ordinal).ToList();

        string? kindBefore = before.Graph.Fragments.FirstOrDefault(f => f.Name == fragment)?.Kind;
        string? kindAfter = after.Graph.Fragments.FirstOrDefault(f => f.Name == fragment)?.Kind;
        KindChange? kindChange = kindBefore is not null && kindAfter is not null && kindBefore != kindAfter
            ? new KindChange(FriendlyKind(kindBefore), FriendlyKind(kindAfter))
            : null;

        HashSet<string> conflictsBefore = before.Graph.Nodes.Where(n => n.Conflict == true).Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        List<string> newConflicts = after.Graph.Nodes.Where(n => n.Conflict == true && !conflictsBefore.Contains(n.Id)).Select(n => n.Id)
            .OrderBy(n => n, StringComparer.Ordinal).ToList();

        HashSet<string> cyclesBefore = before.Graph.Cycles.Select(c => string.Join("→", c)).ToHashSet(StringComparer.Ordinal);
        List<IReadOnlyList<string>> newCycles = after.Graph.Cycles.Where(c => !cyclesBefore.Contains(string.Join("→", c))).ToList();

        Dictionary<string, int> orderBefore = before.Graph.Order.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i, StringComparer.Ordinal);
        int orderChanges = after.Graph.Order.Select((n, i) => (n, i)).Count(x => orderBefore.TryGetValue(x.n, out int j) && j != x.i);

        return new GraphDelta(added, removed, kindChange, newConflicts, newCycles, orderChanges);
    }

    private static string FriendlyKind(string kind) => kind switch
    {
        "function" => "function",
        "helper" => "helper",
        _ => kind,
    };
}
