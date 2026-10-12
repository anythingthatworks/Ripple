using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ripple.Core;

public static class NodeKinds
{
    public const string Global = "global";
    public const string Component = "component";
    public const string Event = "event";
    public const string Builtin = "builtin";
    public const string GlobalListener = "globalListener";
    public const string PerEntityListener = "perEntityListener";
    public const string Sink = "sink";
    public const string Helper = "helper";

    public static bool IsVariable(string kind) => kind is Global or Component or Event or Builtin;
    public static bool IsListener(string kind) => kind is GlobalListener or PerEntityListener or Sink;
}

public static class EdgeKinds
{
    public const string Read = "read";
    public const string Write = "write";
    public const string PreviousRead = "previousRead";

    /// <summary>A listener or helper calling a helper. Not part of the data flow; ignored for ordering.</summary>
    public const string Call = "call";
}

public sealed record GraphNode(
    string Id,
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Type = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Fragment = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? PerEntity = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? MultiWriter = null);

/// <summary>An edge in data-flow direction: variable → reader, writer → variable.</summary>
public sealed record GraphEdge(
    string From,
    string To,
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? SpawnInit = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<SourceLocation>? Locations = null);

/// <summary>A source line behind an edge. <c>Text</c> is the trimmed line; <c>SpawnInit</c> marks a write that only initializes a just-spawned entity.</summary>
public sealed record SourceLocation(
    string Fragment,
    int Line,
    int Column,
    string Text,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? SpawnInit = null);

public sealed record DiagnosticDto(string Severity, string Code, string Message, string? Fragment, int Line, int Column, int EndLine, int EndColumn)
{
    public static DiagnosticDto From(RippleDiagnostic d) =>
        new(d.Severity.ToString().ToLowerInvariant(), d.Code, d.Message, d.Fragment, d.Line, d.Column, d.EndLine, d.EndColumn);
}

public sealed record FragmentInfo(string Name, string Kind);

/// <summary>The bipartite read/write graph of a program, plus derived execution order and diagnostics.</summary>
public sealed class ProgramGraph
{
    public required IReadOnlyList<GraphNode> Nodes { get; init; }
    public required IReadOnlyList<GraphEdge> Edges { get; init; }

    /// <summary>All listeners in execution order: non-sinks topologically, then sinks.</summary>
    public required IReadOnlyList<string> Order { get; init; }

    public required IReadOnlyList<RippleDiagnostic> Diagnostics { get; init; }

    /// <summary>Every fragment with its declaration kind (including records/enums that are not graph nodes).</summary>
    public required IReadOnlyList<FragmentInfo> Fragments { get; init; }

    /// <summary>Each cycle between listeners as a path alternating listener and variable: [L1, X, L2, Y] means L1 writes X, which
    /// L2 reads, and L2 writes Y, which L1 reads.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Cycles { get; init; } = [];

    public GraphNode? Node(string id) => Nodes.FirstOrDefault(n => n.Id == id);

    public IEnumerable<string> Writers(string variable) => Edges.Where(e => e.To == variable && e.Kind == EdgeKinds.Write).Select(e => e.From);
    public IEnumerable<string> Readers(string variable) => Edges.Where(e => e.From == variable && e.Kind == EdgeKinds.Read).Select(e => e.To);
    public IEnumerable<string> PreviousReaders(string variable) => Edges.Where(e => e.From == variable && e.Kind == EdgeKinds.PreviousRead).Select(e => e.To);

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping, // keep source text readable (no escaped + signs)
    };

    public object ToDto() => new
    {
        nodes = Nodes,
        edges = Edges,
        order = Order,
        diagnostics = Diagnostics.Select(DiagnosticDto.From),
        fragments = Fragments,
    };

    public string ToJson() => JsonSerializer.Serialize(ToDto(), JsonOptions);

    public string ToText()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Variables:");
        foreach (var v in Nodes.Where(n => NodeKinds.IsVariable(n.Kind)).OrderBy(n => n.Id, StringComparer.Ordinal))
        {
            var flag = v.MultiWriter == true ? "  [multi-writer]" : "";
            sb.AppendLine($"  {v.Id} : {v.Kind} {v.Type}{flag}");
            sb.AppendLine($"    writers: {List(Writers(v.Id))}");
            sb.AppendLine($"    readers: {List(Readers(v.Id))}");
            var prev = PreviousReaders(v.Id).ToList();
            if (prev.Count > 0) sb.AppendLine($"    previous readers: {List(prev)}");
        }

        sb.AppendLine();
        sb.AppendLine("Execution order:");
        var i = 1;
        foreach (var id in Order)
        {
            var n = Node(id)!;
            sb.AppendLine($"  {i++,2}. {id} ({n.Kind}{(n.Kind == NodeKinds.Sink && n.PerEntity == true ? ", per-entity" : "")})");
        }

        var helpers = Nodes.Where(n => n.Kind == NodeKinds.Helper).Select(n => n.Id).ToList();
        if (helpers.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine($"Helpers: {List(helpers)}");
        }

        sb.AppendLine();
        if (Diagnostics.Count == 0) sb.AppendLine("No diagnostics.");
        else
        {
            sb.AppendLine("Diagnostics:");
            foreach (var d in Diagnostics) sb.AppendLine("  " + d);
        }
        return sb.ToString();

        static string List(IEnumerable<string> items)
        {
            var list = items.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            return list.Count == 0 ? "-" : string.Join(", ", list);
        }
    }
}

/// <summary>Derives execution order from listener reads and writes (section 5.2).</summary>
public static class GraphOrdering
{
    public sealed record Result(IReadOnlyList<string> Order, IReadOnlyList<RippleDiagnostic> Diagnostics, IReadOnlyList<IReadOnlyList<string>> Cycles);

    /// <summary>
    /// A writer of X runs before every reader of X. Self-edges and previous-reads are ignored. When two
    /// listeners both read and write X, X imposes no order between them. Writes that only initialize an
    /// entity spawned in the same listener (whose id never escapes) impose no order at all: nobody else
    /// can observe them this frame (see DECISIONS.md D10, D11).
    /// </summary>
    public static Dictionary<string, SortedDictionary<string, SortedSet<string>>> OrderingEdges(IReadOnlyCollection<ListenerDecl> listeners)
    {
        // edges[from][to] = variables that cause the constraint
        var edges = listeners.ToDictionary(l => l.Name, _ => new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal));
        var variables = listeners.SelectMany(l => l.Writes.Where(l.OrdersWrite)).Distinct();
        foreach (var x in variables)
        {
            foreach (var w in listeners.Where(l => l.OrdersWrite(x)))
            {
                foreach (var r in listeners.Where(l => l.Reads.Contains(x)))
                {
                    if (r.Name == w.Name) continue;
                    if (w.Reads.Contains(x) && r.OrdersWrite(x)) continue; // both read-modify-write X
                    if (!edges[w.Name].TryGetValue(r.Name, out var via))
                        edges[w.Name][r.Name] = via = new SortedSet<string>(StringComparer.Ordinal);
                    via.Add(x);
                }
            }
        }
        return edges;
    }

    public static Result Compute(IReadOnlyCollection<ListenerDecl> all)
    {
        var diagnostics = new List<RippleDiagnostic>();
        var cycles = new List<IReadOnlyList<string>>();
        var listeners = all.Where(l => !l.IsSink).ToList();
        var byName = listeners.ToDictionary(l => l.Name);
        var edges = OrderingEdges(listeners);

        foreach (var scc in StronglyConnected(listeners.Select(l => l.Name).ToList(), edges).Where(c => c.Count > 1))
        {
            var cycle = FindCycle(scc, edges);
            diagnostics.Add(DescribeCycle(cycle, edges, byName));
            cycles.Add(cycle.SelectMany((from, i) => new[] { from, edges[from][cycle[(i + 1) % cycle.Count]].First() }).ToList());
        }

        // Kahn's algorithm with name tie-breaking.
        var indegree = listeners.ToDictionary(l => l.Name, _ => 0);
        foreach (var (_, targets) in edges)
            foreach (var to in targets.Keys)
                indegree[to]++;
        var ready = new SortedSet<string>(indegree.Where(kv => kv.Value == 0).Select(kv => kv.Key), StringComparer.Ordinal);
        var order = new List<string>();
        while (ready.Count > 0)
        {
            var next = ready.Min!;
            ready.Remove(next);
            order.Add(next);
            foreach (var to in edges[next].Keys)
                if (--indegree[to] == 0) ready.Add(to);
        }
        // Listeners stuck in cycles (already reported) go last, by name, so the order stays total.
        order.AddRange(indegree.Keys.Except(order).OrderBy(n => n, StringComparer.Ordinal));

        order.AddRange(all.Where(l => l.IsSink).Select(l => l.Name).OrderBy(n => n, StringComparer.Ordinal));
        return new Result(order, diagnostics, cycles);
    }

    private static List<List<string>> StronglyConnected(List<string> nodes, Dictionary<string, SortedDictionary<string, SortedSet<string>>> edges)
    {
        // Tarjan's algorithm.
        var index = 0;
        var indices = new Dictionary<string, int>();
        var low = new Dictionary<string, int>();
        var stack = new Stack<string>();
        var onStack = new HashSet<string>();
        var result = new List<List<string>>();

        void Visit(string v)
        {
            indices[v] = low[v] = index++;
            stack.Push(v);
            onStack.Add(v);
            foreach (var w in edges[v].Keys)
            {
                if (!indices.ContainsKey(w)) { Visit(w); low[v] = Math.Min(low[v], low[w]); }
                else if (onStack.Contains(w)) low[v] = Math.Min(low[v], indices[w]);
            }
            if (low[v] == indices[v])
            {
                var component = new List<string>();
                string w;
                do { w = stack.Pop(); onStack.Remove(w); component.Add(w); } while (w != v);
                result.Add(component);
            }
        }

        foreach (var n in nodes.OrderBy(n => n, StringComparer.Ordinal))
            if (!indices.ContainsKey(n)) Visit(n);
        return result;
    }

    /// <summary>Finds one concrete cycle through the alphabetically first node of a strongly connected component.</summary>
    private static List<string> FindCycle(List<string> scc, Dictionary<string, SortedDictionary<string, SortedSet<string>>> edges)
    {
        var members = scc.ToHashSet();
        var start = scc.Min(StringComparer.Ordinal)!;
        var parent = new Dictionary<string, string>();
        var queue = new Queue<string>();
        queue.Enqueue(start);
        var seen = new HashSet<string> { start };
        while (queue.Count > 0)
        {
            var v = queue.Dequeue();
            foreach (var w in edges[v].Keys.Where(members.Contains))
            {
                if (w == start)
                {
                    var path = new List<string> { v };
                    while (path[^1] != start) path.Add(parent[path[^1]]);
                    path.Reverse();
                    return path; // start ... v, closing back to start
                }
                if (seen.Add(w)) { parent[w] = v; queue.Enqueue(w); }
            }
        }
        return scc;
    }

    private static RippleDiagnostic DescribeCycle(List<string> cycle, Dictionary<string, SortedDictionary<string, SortedSet<string>>> edges, Dictionary<string, ListenerDecl> byName)
    {
        var steps = new List<string>();
        string? suggestVar = null, suggestIn = null;
        for (var i = 0; i < cycle.Count; i++)
        {
            var from = cycle[i];
            var to = cycle[(i + 1) % cycle.Count];
            var via = edges[from][to].First();
            steps.Add($"{from} writes {via}, which {to} reads");
            suggestVar ??= via;
            suggestIn ??= to;
        }
        var message = $"Cycle between listeners: {string.Join("; ", steps)}. " +
                      $"Break it by reading one of these variables from the previous frame, e.g. Previous({suggestVar}) in {suggestIn}" +
                      (byName[suggestIn!].Kind == ListenerKind.PerEntity ? $" (or a [Previous] in parameter)." : ".");
        return new RippleDiagnostic(Severity.Error, Codes.Cycle, message, cycle[0]);
    }
}
