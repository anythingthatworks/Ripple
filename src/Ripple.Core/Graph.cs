using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ripple.Core;

/// <summary>The two node kinds (REACTIONS_SPEC 8.1). Definitions are not nodes: a defined variable is a variable.</summary>
public static class NodeKinds
{
    public const string Variable = "variable";
    public const string Reaction = "reaction";

    public static bool IsVariable(string kind) => kind == Variable;
    public static bool IsListener(string kind) => kind == Reaction;
}

/// <summary>The edge kinds (REACTIONS_SPEC 8.2).</summary>
public static class EdgeKinds
{
    /// <summary>Variable → reaction: runs it (<see cref="GraphEdge.Mark"/> "change" or "write"). Heavy.</summary>
    public const string Trigger = "trigger";

    /// <summary>Variable → reaction: runs it next instant (a <c>Next</c> trigger). Heavy, dashed.</summary>
    public const string Next = "next";

    /// <summary>Variable → defined variable: the definition reads it. Heavy.</summary>
    public const string Defines = "defines";

    /// <summary>Variable → reaction: the reaction uses the value (the start of the instant). Never causes a run. Thin.</summary>
    public const string Read = "read";

    /// <summary>Reaction → variable: sets or adds to it (<see cref="GraphEdge.Mark"/>). Heavy.</summary>
    public const string Write = "write";

    /// <summary>Reaction → component: writes that only initialize entities the reaction just spawned. Hidden by default.</summary>
    public const string SpawnInit = "spawnInit";

    /// <summary>Calling a helper. Not a graph edge; kept for source sites and navigation.</summary>
    public const string Call = "call";

    public static bool IsTrigger(string kind) => kind is Trigger or Next;

    /// <summary>Edges that can make something run or change this instant (drawn heavy).</summary>
    public static bool IsCause(string kind) => kind is Trigger or Defines or Write;
}

/// <param name="PerEntity">One value per entity (a variable), or runs per entity (a reaction): drawn as a stack.</param>
/// <param name="World">"input" or "output" for the world's built-in variables.</param>
/// <param name="Defined">A defined variable (it has a definition).</param>
/// <param name="Conflict">A variable with more than one setter that something cares about (REACTIONS_SPEC 5.2).</param>
/// <param name="Label">A reaction's label from its key ("each frame, per Position, Velocity"): when it runs, next to what it is called.</param>
/// <param name="Key">A reaction's key ("on Written DeltaTime per Position Velocity"): one block per key.</param>
public sealed record GraphNode(
    string Id,
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Type = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Fragment = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? PerEntity = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? World = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Defined = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Conflict = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Label = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Key = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? Watch = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? View = null);

/// <summary>
/// An edge in data-flow direction. <paramref name="Mark"/> is "set" or "add" on writes, and "change" or "write" on triggers
/// (what runs the reaction).
/// </summary>
public sealed record GraphEdge(
    string From,
    string To,
    string Kind,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Mark = null,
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

/// <summary>
/// A derived group (REACTIONS_SPEC 8.4) around a tag or kind component: the reactions that iterate over it, are triggered
/// by it or spawn entities with it, and the per-entity definitions and definition parts that take it.
/// </summary>
/// <param name="Members">Reaction ids and defined variables in the group.</param>
public sealed record GraphGroup(string Component, IReadOnlyList<string> Members);

/// <summary>
/// A trigger loop (REACTIONS_SPEC 6.3): <paramref name="Path"/> alternates items and variables ([A, X, B, Y] means A writes
/// or defines X, which causes B, and so on back to A). <paramref name="Links"/> are the triggers that could wait a frame
/// (variable, reaction); empty for a loop through definitions only.
/// </summary>
public sealed record GraphLoop(IReadOnlyList<string> Path, IReadOnlyList<(string Variable, string Reaction)> Links);

/// <summary>The program's graph of variables and reactions, plus the derived schedule and diagnostics.</summary>
public sealed class ProgramGraph
{
    public required IReadOnlyList<GraphNode> Nodes { get; init; }
    public required IReadOnlyList<GraphEdge> Edges { get; init; }

    /// <summary>Every reaction and definition in schedule order (REACTIONS_SPEC 5.1): reaction ids and defined variables.</summary>
    public required IReadOnlyList<string> Order { get; init; }

    public required IReadOnlyList<RippleDiagnostic> Diagnostics { get; init; }

    /// <summary>Every fragment with its declaration kind (including records/enums that are not graph nodes).</summary>
    public required IReadOnlyList<FragmentInfo> Fragments { get; init; }

    public IReadOnlyList<GraphGroup> Groups { get; init; } = [];

    /// <summary>The trigger and definition loops found (each an error).</summary>
    public IReadOnlyList<GraphLoop> Loops { get; init; } = [];

    /// <summary>Each loop as a path, for older callers.</summary>
    public IReadOnlyList<IReadOnlyList<string>> Cycles => Loops.Select(l => l.Path).ToList();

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
        groups = Groups,
        loops = Loops.Select(l => new { path = l.Path, links = l.Links.Select(k => new { variable = k.Variable, reaction = k.Reaction }) }),
        diagnostics = Diagnostics.Select(DiagnosticDto.From),
        fragments = Fragments,
    };

    public string ToJson() => JsonSerializer.Serialize(ToDto(), JsonOptions);

    public string ToText()
    {
        StringBuilder sb = new StringBuilder();
        sb.AppendLine("Variables:");
        foreach (GraphNode? v in Nodes.Where(n => n.Kind == NodeKinds.Variable).OrderBy(n => n.Id, StringComparer.Ordinal))
        {
            List<string> badges = new[] { v.PerEntity == true ? "per entity" : null, v.Defined == true ? "defined" : null, v.World, v.Conflict == true ? "set conflict" : null }
                .OfType<string>().ToList();
            sb.AppendLine($"  {v.Id} : {v.Type}{(badges.Count > 0 ? "  [" + string.Join(", ", badges) + "]" : "")}");
            if (v.Defined == true) sb.AppendLine($"    defined from: {List(Edges.Where(e => e.To == v.Id && e.Kind == EdgeKinds.Defines).Select(e => e.From))}");
            IEnumerable<string> writers = Edges.Where(e => e.To == v.Id && e.Kind is EdgeKinds.Write or EdgeKinds.SpawnInit)
                .Select(e => e.Kind == EdgeKinds.SpawnInit ? $"{LabelOf(e.From)} (spawn-init)" : $"{LabelOf(e.From)} ({e.Mark})");
            sb.AppendLine($"    writers: {List(writers)}");
            sb.AppendLine($"    triggers: {List(Edges.Where(e => e.From == v.Id && EdgeKinds.IsTrigger(e.Kind)).Select(e => LabelOf(e.To)))}");
            sb.AppendLine($"    defines: {List(Edges.Where(e => e.From == v.Id && e.Kind == EdgeKinds.Defines).Select(e => e.To))}");
            sb.AppendLine($"    readers: {List(Readers(v.Id).Select(LabelOf))}");
        }

        sb.AppendLine();
        sb.AppendLine("Schedule:");
        int i = 1;
        foreach (string id in Order)
        {
            GraphNode? n = Node(id);
            sb.AppendLine(n?.Kind == NodeKinds.Reaction
                ? $"  {i++,2}. {n.Label} ({id})"
                : $"  {i++,2}. {id} (definition)");
        }

        if (Groups.Count > 0)
        {
            sb.AppendLine();
            sb.AppendLine("Groups:");
            foreach (GraphGroup g in Groups) sb.AppendLine($"  {g.Component}: {string.Join(", ", g.Members.Select(LabelOf))}");
        }

        sb.AppendLine();
        if (Diagnostics.Count == 0) sb.AppendLine("No diagnostics.");
        else
        {
            sb.AppendLine("Diagnostics:");
            foreach (RippleDiagnostic d in Diagnostics) sb.AppendLine("  " + d);
        }
        return sb.ToString();

        string LabelOf(string id) => Node(id) is { Kind: NodeKinds.Reaction, Label: { } label } ? label : id;

        static string List(IEnumerable<string> items)
        {
            List<string> list = items.Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            return list.Count == 0 ? "-" : string.Join(", ", list);
        }
    }
}

/// <summary>
/// The schedule (REACTIONS_SPEC 5.1): a topological sort over cause edges. A reaction that writes X (not only to initialize
/// entities it spawned) comes before a definition that reads X and before a reaction triggered by X, unless the trigger is
/// <c>Next</c>; a definition comes before what reads or triggers on its variable. Reads by reactions never order anything.
/// Loops are errors (6.3): the analyzer never chooses which link waits a frame.
/// </summary>
public static class Schedule
{
    /// <summary>One thing that runs: a reaction (id = its key) or a definition (id = its variable).</summary>
    public sealed record Item(string Id, bool IsDefinition, IReadOnlySet<string> Inputs, IReadOnlySet<string> Outputs);

    public sealed record Result(IReadOnlyList<string> Order, IReadOnlyList<GraphLoop> Loops);

    public static IReadOnlyList<Item> Items(IEnumerable<ListenerDecl> reactions, IEnumerable<DefinitionDecl> definitions)
    {
        List<Item> items = new List<Item>();
        foreach (ListenerDecl r in reactions)
        {
            HashSet<string> inputs = r.Triggers.Where(t => !t.Next).Select(t => t.Variable).ToHashSet(StringComparer.Ordinal);
            HashSet<string> outputs = r.Writes.Where(r.OrdersWrite).ToHashSet(StringComparer.Ordinal);
            items.Add(new Item(r.Name, false, inputs, outputs));
        }
        foreach (DefinitionDecl d in definitions)
            items.Add(new Item(d.Variable, true, d.Reads.ToHashSet(StringComparer.Ordinal), new HashSet<string>([d.Variable], StringComparer.Ordinal)));
        return items;
    }

    public static Result Compute(IReadOnlyList<Item> items, IComparer<string>? tiebreak = null)
    {
        tiebreak ??= StringComparer.Ordinal;
        List<GraphLoop> loops = FindLoops(items);
        return new Result(Order(items, tiebreak), loops);
    }

    /// <summary>Kahn's algorithm with a stable tiebreak; whatever is left in loops (an error) follows by tiebreak.</summary>
    public static IReadOnlyList<string> Order(IReadOnlyList<Item> items, IComparer<string> tiebreak)
    {
        Dictionary<string, List<string>> successors = Successors(items);
        Dictionary<string, int> indegree = items.ToDictionary(i => i.Id, _ => 0, StringComparer.Ordinal);
        foreach ((string _, List<string>? next) in successors) foreach (string n in next) indegree[n]++;
        SortedSet<string> ready = new SortedSet<string>(indegree.Where(k => k.Value == 0).Select(k => k.Key), tiebreak);
        List<string> order = new List<string>();
        HashSet<string> done = new HashSet<string>(StringComparer.Ordinal);
        while (true)
        {
            while (ready.Count > 0)
            {
                string id = ready.Min!;
                ready.Remove(id);
                order.Add(id);
                done.Add(id);
                foreach (string n in successors[id])
                    if (--indegree[n] == 0) ready.Add(n);
            }
            string? rest = items.Select(i => i.Id).Where(id => !done.Contains(id)).Order(tiebreak).FirstOrDefault();
            if (rest is null) break;
            indegree[rest] = 0;
            ready.Add(rest);
        }
        return order;
    }

    private static Dictionary<string, List<string>> Successors(IReadOnlyList<Item> items)
    {
        Dictionary<string, List<Item>> byInput = new Dictionary<string, List<Item>>(StringComparer.Ordinal);
        foreach (Item item in items)
            foreach (string v in item.Inputs)
                (byInput.TryGetValue(v, out List<Item>? list) ? list : byInput[v] = []).Add(item);
        Dictionary<string, List<string>> successors = items.ToDictionary(i => i.Id, _ => new List<string>(), StringComparer.Ordinal);
        foreach (Item item in items)
            foreach (string v in item.Outputs)
                if (byInput.TryGetValue(v, out List<Item>? consumers))
                    foreach (Item c in consumers)
                        if (!successors[item.Id].Contains(c.Id)) successors[item.Id].Add(c.Id);
        return successors;
    }

    /// <summary>One loop per strongly connected component of the cause graph (Tarjan), as its shortest cycle through the first item.</summary>
    private static List<GraphLoop> FindLoops(IReadOnlyList<Item> items)
    {
        Dictionary<string, Item> byId = items.ToDictionary(i => i.Id, StringComparer.Ordinal);
        Dictionary<string, List<string>> successors = Successors(items);
        Dictionary<string, int> index = new Dictionary<string, int>(StringComparer.Ordinal);
        Dictionary<string, int> low = new Dictionary<string, int>(StringComparer.Ordinal);
        Stack<string> stack = new Stack<string>();
        HashSet<string> onStack = new HashSet<string>(StringComparer.Ordinal);
        List<List<string>> components = new List<List<string>>();
        int counter = 0;

        void Strong(string v)
        {
            index[v] = low[v] = counter++;
            stack.Push(v);
            onStack.Add(v);
            foreach (string w in successors[v])
            {
                if (!index.ContainsKey(w)) { Strong(w); low[v] = Math.Min(low[v], low[w]); }
                else if (onStack.Contains(w)) low[v] = Math.Min(low[v], index[w]);
            }
            if (low[v] != index[v]) return;
            List<string> component = new List<string>();
            string x;
            do { x = stack.Pop(); onStack.Remove(x); component.Add(x); } while (x != v);
            components.Add(component);
        }
        foreach (Item? item in items.OrderBy(i => i.Id, StringComparer.Ordinal)) if (!index.ContainsKey(item.Id)) Strong(item.Id);

        List<GraphLoop> loops = new List<GraphLoop>();
        foreach (List<string> component in components)
        {
            HashSet<string> members = component.ToHashSet(StringComparer.Ordinal);
            string start = component.Order(StringComparer.Ordinal).First();
            if (component.Count == 1 && !successors[start].Contains(start)) continue;
            // Shortest path from start back to start inside the component (BFS).
            Dictionary<string, string> previous = new Dictionary<string, string>(StringComparer.Ordinal);
            Queue<string> queue = new Queue<string>([start]);
            bool found = false;
            while (queue.Count > 0 && !found)
            {
                string v = queue.Dequeue();
                foreach (string? w in successors[v].Where(members.Contains).Order(StringComparer.Ordinal))
                {
                    if (w == start) { previous[start] = v; found = true; break; }
                    if (previous.ContainsKey(w)) continue;
                    previous[w] = v;
                    queue.Enqueue(w);
                }
            }
            List<string> cycle = new List<string> { start };
            for (string v = previous[start]; v != start; v = previous[v]) cycle.Insert(1, v);
            // Interleave the variables that carry each step.
            List<string> path = new List<string>();
            List<(string, string)> links = new List<(string, string)>();
            for (int k = 0; k < cycle.Count; k++)
            {
                Item from = byId[cycle[k]];
                Item to = byId[cycle[(k + 1) % cycle.Count]];
                string via = from.Outputs.Where(to.Inputs.Contains).Order(StringComparer.Ordinal).First();
                path.Add(from.Id);
                path.Add(via);
                if (!to.IsDefinition) links.Add((via, to.Id));
            }
            loops.Add(new GraphLoop(path, links));
        }
        return loops;
    }

    /// <summary>"A writes X, which triggers B; B writes Y, which defines Z; …" for a loop path.</summary>
    public static string Describe(GraphLoop loop, Func<string, string> label, Func<string, bool> isDefinition)
    {
        List<string> steps = new List<string>();
        for (int k = 0; k < loop.Path.Count; k += 2)
        {
            string item = loop.Path[k];
            string via = loop.Path[k + 1];
            string next = loop.Path[(k + 2) % loop.Path.Count];
            string verb = isDefinition(item) ? "defines" : "writes";
            string effect = isDefinition(next) ? $"which {next}'s definition reads" : $"which triggers {label(next)}";
            steps.Add($"{(isDefinition(item) ? $"the definition of {item}" : label(item))} {verb} {via}, {effect}");
        }
        return string.Join("; ", steps);
    }
}
