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
        var model = _model;
        var disk = model.Analysis;
        var analysis = AnalyzeBuffer(request.Fragment, request.Text);
        var diskDiagnostics = disk.Diagnostics.ToHashSet();

        var mine = analysis.Diagnostics.Where(d => d.Fragment == request.Fragment).ToList();
        var other = analysis.Diagnostics.Where(d => d.Fragment != request.Fragment && !diskDiagnostics.Contains(d)).ToList();
        var unchanged = model.Texts.TryGetValue(request.Fragment, out var onDisk) && onDisk == request.Text;
        var delta = unchanged ? GraphDelta.Empty : Delta(disk, analysis, request.Fragment);

        var listeners = analysis.Listeners.Values.Where(l => l.Fragment == request.Fragment)
            .Select(l => new ListenerSummary(l.Name, l.Syntax.Identifier.GetLocation().GetMappedLineSpan().StartLinePosition.Line + 1,
                l.Reads.Concat(l.Triggers.Select(t => t.Variable)).Distinct().OrderBy(n => n, StringComparer.Ordinal).ToList(),
                l.Writes.ToList()))
            .ToList();

        var reads = analysis.Listeners.Values.Where(l => l.Fragment == request.Fragment)
            .SelectMany(l => l.Sites)
            .Where(s => s.Kind == EdgeKinds.Read && s.Location.Fragment == request.Fragment
                        && analysis.Variables.TryGetValue(s.Target, out var v) && v.Kind == VariableKind.Global)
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

        var old = Edges(before.Graph);
        var now = Edges(after.Graph);
        var added = now.Except(old).OrderBy(e => e.From, StringComparer.Ordinal).ThenBy(e => e.To, StringComparer.Ordinal).ToList();
        var removed = old.Except(now).OrderBy(e => e.From, StringComparer.Ordinal).ThenBy(e => e.To, StringComparer.Ordinal).ToList();

        var kindBefore = before.Graph.Fragments.FirstOrDefault(f => f.Name == fragment)?.Kind;
        var kindAfter = after.Graph.Fragments.FirstOrDefault(f => f.Name == fragment)?.Kind;
        var kindChange = kindBefore is not null && kindAfter is not null && kindBefore != kindAfter
            ? new KindChange(FriendlyKind(kindBefore), FriendlyKind(kindAfter))
            : null;

        var conflictsBefore = before.Graph.Nodes.Where(n => n.Conflict == true).Select(n => n.Id).ToHashSet(StringComparer.Ordinal);
        var newConflicts = after.Graph.Nodes.Where(n => n.Conflict == true && !conflictsBefore.Contains(n.Id)).Select(n => n.Id)
            .OrderBy(n => n, StringComparer.Ordinal).ToList();

        var cyclesBefore = before.Graph.Cycles.Select(c => string.Join("→", c)).ToHashSet(StringComparer.Ordinal);
        var newCycles = after.Graph.Cycles.Where(c => !cyclesBefore.Contains(string.Join("→", c))).ToList();

        var orderBefore = before.Graph.Order.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i, StringComparer.Ordinal);
        var orderChanges = after.Graph.Order.Select((n, i) => (n, i)).Count(x => orderBefore.TryGetValue(x.n, out var j) && j != x.i);

        return new GraphDelta(added, removed, kindChange, newConflicts, newCycles, orderChanges);
    }

    private static string FriendlyKind(string kind) => kind switch
    {
        "function" => "function",
        "helper" => "helper",
        _ => kind,
    };
}
