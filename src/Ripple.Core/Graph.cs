using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ripple.Core;

/// <summary>The two node kinds (TRIGGERS_SPEC 7.1). Components, world inputs and outputs, and per-entity functions are badges.</summary>
public static class NodeKinds
{
    public const string Variable = "variable";
    public const string Function = "function";

    public static bool IsVariable(string kind) => kind == Variable;
    public static bool IsListener(string kind) => kind == Function;
}

/// <summary>The edge kinds (TRIGGERS_SPEC 7.1).</summary>
public static class EdgeKinds
{
    /// <summary>Variable → function: run once for every write.</summary>
    public const string OnSet = "onSet";

    /// <summary>Variable → function: run once when the settled value differs from the start value.</summary>
    public const string OnChange = "onChange";

    /// <summary>Variable → function: the function uses the value (the start snapshot). Never causes a run.</summary>
    public const string Read = "read";

    /// <summary>Function → variable: the function sets or adds to it (<see cref="GraphEdge.Mark"/>).</summary>
    public const string Write = "write";

    /// <summary>Function → component: writes that only initialize entities the function just spawned.</summary>
    public const string SpawnInit = "spawnInit";

    /// <summary>A function calling a helper. Not a graph edge; kept for source sites and navigation.</summary>
    public const string Call = "call";

    public static bool IsTrigger(string kind) => kind is OnSet or OnChange;
}

/// <param name="Component">A component table (one variable per entity).</param>
/// <param name="World">"input" or "output" for the world's built-in variables.</param>
/// <param name="PerEntity">A function that runs per entity.</param>
/// <param name="Conflict">A variable with more than one setter that something cares about (TRIGGERS_SPEC 6).</param>
public sealed record GraphNode(
    string Id,
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Type = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Fragment = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Component = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? World = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? PerEntity = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Conflict = null);

/// <summary>
/// An edge in data-flow direction: variable → function (onSet, onChange, read), function → variable (write, spawnInit).
/// <paramref name="Mark"/> is "set" or "add" on writes; <paramref name="Deferred"/> marks the trigger edge that breaks a
/// feedback loop (delivered in the next instant, drawn dashed).
/// </summary>
public sealed record GraphEdge(
    string From,
    string To,
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Mark = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Deferred = null,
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

/// <summary>The program's graph of variables and functions, plus the derived schedule and diagnostics.</summary>
public sealed class ProgramGraph
{
    public required IReadOnlyList<GraphNode> Nodes { get; init; }
    public required IReadOnlyList<GraphEdge> Edges { get; init; }

    /// <summary>Every function in schedule order (TRIGGERS_SPEC 5.1).</summary>
    public required IReadOnlyList<string> Order { get; init; }

    public required IReadOnlyList<RippleDiagnostic> Diagnostics { get; init; }

    /// <summary>Every fragment with its declaration kind (including records/enums that are not graph nodes).</summary>
    public required IReadOnlyList<FragmentInfo> Fragments { get; init; }

    /// <summary>
    /// Each feedback loop, as a path alternating function and variable: [F, X, G, Y] means F writes X, which triggers G,
    /// and G writes Y, which triggers F. One trigger edge in each is deferred.
    /// </summary>
    public IReadOnlyList<IReadOnlyList<string>> Cycles { get; init; } = [];

    public GraphNode? Node(string id) => Nodes.FirstOrDefault(n => n.Id == id);

    public IEnumerable<string> Writers(string variable) => Edges.Where(e => e.To == variable && e.Kind is EdgeKinds.Write or EdgeKinds.SpawnInit).Select(e => e.From);
    public IEnumerable<string> Readers(string variable) => Edges.Where(e => e.From == variable && e.Kind == EdgeKinds.Read).Select(e => e.To);
    public IEnumerable<string> Listeners(string variable) => Edges.Where(e => e.From == variable && EdgeKinds.IsTrigger(e.Kind)).Select(e => e.To);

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
        foreach (var v in Nodes.Where(n => n.Kind == NodeKinds.Variable).OrderBy(n => n.Id, StringComparer.Ordinal))
        {
            var badges = new[] { v.Component == true ? "component" : null, v.World, v.Conflict == true ? "set conflict" : null }.OfType<string>().ToList();
            sb.AppendLine($"  {v.Id} : {v.Type}{(badges.Count > 0 ? "  [" + string.Join(", ", badges) + "]" : "")}");
            var writers = Edges.Where(e => e.To == v.Id && e.Kind is EdgeKinds.Write or EdgeKinds.SpawnInit)
                .Select(e => e.Kind == EdgeKinds.SpawnInit ? $"{e.From} (spawn-init)" : $"{e.From} ({e.Mark})");
            sb.AppendLine($"    writers: {List(writers)}");
            sb.AppendLine($"    triggers: {List(Edges.Where(e => e.From == v.Id && EdgeKinds.IsTrigger(e.Kind)).Select(e => $"{e.To} ({(e.Kind == EdgeKinds.OnSet ? "on set" : "on change")}{(e.Deferred == true ? ", deferred" : "")})"))}");
            sb.AppendLine($"    readers: {List(Readers(v.Id))}");
        }

        sb.AppendLine();
        sb.AppendLine("Schedule:");
        var i = 1;
        foreach (var id in Order)
        {
            var n = Node(id)!;
            sb.AppendLine($"  {i++,2}. {id}{(n.PerEntity == true ? " (per entity)" : "")}");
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

/// <summary>Derives the schedule from trigger edges and breaks feedback loops (TRIGGERS_SPEC 5.1, 5.3).</summary>
public static class GraphOrdering
{
    public sealed record Result(IReadOnlyList<string> Order, IReadOnlyList<RippleDiagnostic> Diagnostics, IReadOnlyList<IReadOnlyList<string>> Cycles);

    /// <summary>Most elementary cycles counted while choosing which edges to defer.</summary>
    private const int CycleCap = 20000;

    /// <summary>
    /// Ordering edges: if F writes X (not only to initialize entities it spawned) and G triggers on X through an edge that is
    /// not deferred, F runs before G. Read edges never order anything.
    /// </summary>
    public static Dictionary<string, SortedDictionary<string, SortedSet<string>>> OrderingEdges(IReadOnlyCollection<ListenerDecl> functions)
    {
        var edges = functions.ToDictionary(f => f.Name, _ => new SortedDictionary<string, SortedSet<string>>(StringComparer.Ordinal));
        foreach (var g in functions)
        {
            foreach (var t in g.Triggers.Where(t => !t.Deferred))
            {
                foreach (var w in functions.Where(f => f.OrdersWrite(t.Variable)))
                {
                    if (w.Name == g.Name) continue;
                    if (!edges[w.Name].TryGetValue(g.Name, out var via)) edges[w.Name][g.Name] = via = new SortedSet<string>(StringComparer.Ordinal);
                    via.Add(t.Variable);
                }
            }
        }
        return edges;
    }

    /// <summary>Breaks every feedback loop by deferring trigger edges, then orders the functions with name tie-breaking.</summary>
    public static Result Compute(IReadOnlyCollection<ListenerDecl> functions)
    {
        var (diagnostics, cycles) = DeferCycles(functions);
        return new Result(Order(functions, StringComparer.Ordinal), diagnostics, cycles);
    }

    /// <summary>
    /// The schedule: a topological sort of the ordering edges. <paramref name="tiebreak"/> orders functions that are free to run
    /// in any order (by name normally; results must not depend on it).
    /// </summary>
    public static IReadOnlyList<string> Order(IReadOnlyCollection<ListenerDecl> functions, IComparer<string> tiebreak)
    {
        var edges = OrderingEdges(functions);
        var indegree = functions.ToDictionary(f => f.Name, _ => 0);
        foreach (var (_, targets) in edges)
            foreach (var to in targets.Keys)
                indegree[to]++;
        var ready = new SortedSet<string>(indegree.Where(kv => kv.Value == 0).Select(kv => kv.Key), tiebreak);
        var order = new List<string>();
        while (ready.Count > 0)
        {
            var next = ready.Min!;
            ready.Remove(next);
            order.Add(next);
            foreach (var to in edges[next].Keys)
                if (--indegree[to] == 0) ready.Add(to);
        }
        // Anything left would be in a cycle, but every cycle has a deferred edge; keep the order total regardless.
        order.AddRange(indegree.Keys.Except(order).OrderBy(n => n, tiebreak));
        return order;
    }

    /// <summary>
    /// While trigger edges form cycles (F writes X, which triggers G, …, which triggers F), defers the trigger edge that lies on
    /// the most elementary cycles (ties: by "variable→function" name), and reports each with an info diagnostic.
    /// </summary>
    private static (List<RippleDiagnostic> Diagnostics, List<IReadOnlyList<string>> Cycles) DeferCycles(IReadOnlyCollection<ListenerDecl> functions)
    {
        var diagnostics = new List<RippleDiagnostic>();
        var reported = new List<IReadOnlyList<string>>();
        var byName = functions.ToDictionary(f => f.Name, StringComparer.Ordinal);
        for (var round = 0; round < 1000; round++)
        {
            var cycles = ElementaryCycles(functions);
            if (cycles.Count == 0) break;

            // Count cycles per trigger edge (variable → function), which appear in a cycle as [.., X, G, ..].
            var counts = new Dictionary<(string Variable, string Function), int>();
            foreach (var cycle in cycles)
                for (var i = 0; i < cycle.Count; i += 2)
                {
                    var key = (cycle[(i + cycle.Count - 1) % cycle.Count], cycle[i]);
                    counts[key] = counts.GetValueOrDefault(key) + 1;
                }
            var chosen = counts.OrderByDescending(c => c.Value).ThenBy(c => $"{c.Key.Variable}→{c.Key.Function}", StringComparer.Ordinal).First().Key;
            var function = byName[chosen.Function];
            foreach (var t in function.Triggers.Where(t => t.Variable == chosen.Variable)) t.Deferred = true;

            var example = cycles.Where(c => Breaks(c, chosen)).OrderBy(c => c.Count).ThenBy(c => string.Join("|", c), StringComparer.Ordinal).First();
            reported.Add(example);
            diagnostics.Add(new RippleDiagnostic(Severity.Info, Codes.DeferredTrigger,
                $"Feedback loop: {Describe(example)}. {chosen.Function}'s trigger on {chosen.Variable} is deferred: what it carries is delivered at the start of the next instant.",
                function.Fragment));
        }
        return (diagnostics, reported);
    }

    private static bool Breaks(IReadOnlyList<string> cycle, (string Variable, string Function) edge)
    {
        for (var i = 0; i < cycle.Count; i += 2)
            if (cycle[i] == edge.Function && cycle[(i + cycle.Count - 1) % cycle.Count] == edge.Variable) return true;
        return false;
    }

    private static string Describe(IReadOnlyList<string> cycle)
    {
        var steps = new List<string>();
        for (var i = 0; i < cycle.Count; i += 2)
            steps.Add($"{cycle[i]} writes {cycle[i + 1]}, which triggers {cycle[(i + 2) % cycle.Count]}");
        return string.Join("; ", steps);
    }

    /// <summary>
    /// Every elementary cycle of the bipartite graph (function → variable it writes → function it triggers), as paths
    /// [F, X, G, Y, …] starting at the alphabetically first function on the cycle. Capped at <see cref="CycleCap"/>.
    /// </summary>
    private static List<IReadOnlyList<string>> ElementaryCycles(IReadOnlyCollection<ListenerDecl> functions)
    {
        var names = functions.Select(f => f.Name).OrderBy(n => n, StringComparer.Ordinal).ToList();
        var index = names.Select((n, i) => (n, i)).ToDictionary(x => x.n, x => x.i, StringComparer.Ordinal);
        // next[f] = (variable, function) steps from f: f writes the variable, which triggers the function (not deferred).
        var next = names.ToDictionary(n => n, _ => new List<(string Variable, string Function)>(), StringComparer.Ordinal);
        foreach (var g in functions)
            foreach (var t in g.Triggers.Where(t => !t.Deferred))
                foreach (var w in functions.Where(f => f.OrdersWrite(t.Variable)))
                    next[w.Name].Add((t.Variable, g.Name));
        foreach (var list in next.Values) list.Sort((a, b) => string.CompareOrdinal(a.Variable + "|" + a.Function, b.Variable + "|" + b.Function));

        var cycles = new List<IReadOnlyList<string>>();
        var path = new List<string>();
        var onPath = new HashSet<string>(StringComparer.Ordinal);
        foreach (var start in names)
        {
            var s = index[start];
            void Walk(string at)
            {
                foreach (var (variable, function) in next[at])
                {
                    if (cycles.Count >= CycleCap) return;
                    if (function == start)
                    {
                        cycles.Add([.. path, variable]);
                        continue;
                    }
                    if (index[function] < s || onPath.Contains(function)) continue;
                    path.Add(variable);
                    path.Add(function);
                    onPath.Add(function);
                    Walk(function);
                    onPath.Remove(function);
                    path.RemoveAt(path.Count - 1);
                    path.RemoveAt(path.Count - 1);
                }
            }
            path.Clear();
            path.Add(start);
            onPath.Clear();
            onPath.Add(start);
            Walk(start);
            if (cycles.Count >= CycleCap) break;
        }
        return cycles;
    }
}
