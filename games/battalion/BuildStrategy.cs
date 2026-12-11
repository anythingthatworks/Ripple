// The strategy layer of a map: its important points and the pathways between them.
//  Points: every objective (towns, factories and oil fields are buildings; bridges; crossroads; entry roads, where supply
//  comes from), every other road junction CrossSpacing from the rest, and high ground: hexes that are the highest within HillRadius metres and stand at least HillProminence
//  metres above the ground HillRing metres around, the most prominent first, none closer than HillSpacing to another point.
//  Pathways: the ground is shared out between the points by travel effort (a hex belongs to the point it is cheapest to
//  reach from); two points whose shares touch are neighbours, joined by the cheapest path across the border. A pathway
//  that a detour through a third point makes barely longer (DetourSlack) is left out: that point lies on the way.
//  Effort is metres: a road halves it, forest makes it 1.6 times, every metre climbed costs ClimbCost and descended
//  DescentCost; water without a bridge cannot be crossed.
//  Supply: for each side, every point's cheapest truck route over the ground back to one of that side's supply roads
//  (SupplyPath), and the starting front (Front): the borders between ground nearer one side's supply and the other's.
StrategyMap BuildStrategy(HexMap m, float hm)
{
    const float HillRadius = 300, HillRing = 600, HillProminence = 20, HillSpacing = 600, CrossSpacing = 300;
    const int MaxHills = 24;
    const float ClimbCost = 8, DescentCost = 2, DetourSlack = 1.12f;
    const float TruckRoad = 0.4f, TruckOff = 1.6f; // Config.RoadMult and LogOffroadMult
    int n = m.N;
    if (n == 0) return new StrategyMap(ImmutableArray<StratNode>.Empty, ImmutableArray<StratEdge>.Empty, ImmutableArray<int>.Empty);
    float[] h = new float[n];
    for (int t = 0; t < n; t++) h[t] = HexHeight(m, hm, t);
    bool Water(int t) => m.Lake[t] || (m.River[t] && !m.Bridge[t]);
    bool RoadLink(int a, int b) => m.RoadEdges.Contains((long)Math.Min(a, b) * n + Math.Max(a, b));

    // points: the objectives
    ImmutableArray<StratNode>.Builder nodes = ImmutableArray.CreateBuilder<StratNode>();
    ImmutableArray<int[]>.Builder seeds = ImmutableArray.CreateBuilder<int[]>();
    foreach (Objective o in m.Objs)
    {
        string kind = o.Kind switch
        {
            ObjKind.City => "town", ObjKind.Factory => "factory", ObjKind.Oil => "oil",
            ObjKind.Bridge => "bridge", ObjKind.Junction => "crossroads", _ => "supply",
        };
        nodes.Add(new StratNode(nodes.Count, kind, o.Center, o.Tiles.Length, h[o.Center], 0, o.Id, o.Kind == ObjKind.Entry ? o.Home : -1));
        seeds.Add([.. o.Tiles]);
    }

    // points: crossroads the objectives leave out (three or more roads meet, CrossSpacing from any other point)
    int crossGap = (int)MathF.Ceiling(CrossSpacing / hm);
    for (int t = 0; t < n; t++)
    {
        if (!m.Road[t] || m.Bridge[t] || m.Feat[t] != Feature.None || m.Nb[t].Count(x => RoadLink(t, x)) < 3) continue;
        if (nodes.Any(p => Hdist(m, p.Tile, t) < crossGap)) continue;
        nodes.Add(new StratNode(nodes.Count, "crossroads", t, 1, h[t], 0, -1));
        seeds.Add([t]);
    }

    // points: high ground
    int rTop = Math.Max(1, (int)MathF.Round(HillRadius / hm));
    int rRing = Math.Max(rTop + 1, (int)MathF.Round(HillRing / hm));
    int spacing = (int)MathF.Ceiling(HillSpacing / hm);
    ImmutableArray<(int Tile, float Prominence)>.Builder hills = ImmutableArray.CreateBuilder<(int Tile, float Prominence)>();
    for (int t = 0; t < n; t++)
    {
        if (Water(t)) continue;
        bool top = true;
        foreach (int x in InRadius(m, t, rTop))
            if (h[x] > h[t] || (h[x] == h[t] && x < t)) { top = false; break; }
        if (!top) continue;
        float sum = 0;
        int count = 0;
        foreach (int x in InRadius(m, t, rRing))
            if (Hdist(m, t, x) == rRing) { sum += h[x]; count++; }
        if (count == 0) continue;
        float prominence = h[t] - sum / count;
        if (prominence >= HillProminence) hills.Add((t, prominence));
    }
    int added = 0;
    foreach ((int tile, float prominence) in hills.OrderByDescending(x => x.Prominence).ThenBy(x => x.Tile))
    {
        if (added >= MaxHills) break;
        if (nodes.Any(p => Hdist(m, p.Tile, tile) < spacing)) continue;
        nodes.Add(new StratNode(nodes.Count, "hill", tile, 1, h[tile], prominence, -1));
        seeds.Add([tile]);
        added++;
    }

    // the ground shared out by effort (all points at once)
    float Step(int a, int b)
    {
        if (Water(b)) return float.PositiveInfinity;
        float c = RoadLink(a, b) ? hm * 0.5f : m.Forest[b] ? hm * 1.6f : hm;
        float d = h[b] - h[a];
        return c + (d > 0 ? d * ClimbCost : -d * DescentCost);
    }
    float[] dist = new float[n];
    int[] owner = new int[n];
    int[] came = new int[n];
    System.Collections.Generic.PriorityQueue<int, float> heap = new System.Collections.Generic.PriorityQueue<int, float>();
    for (int t = 0; t < n; t++) { dist[t] = float.PositiveInfinity; owner[t] = -1; came[t] = -1; }
    for (int i = 0; i < seeds.Count; i++)
        foreach (int t in seeds[i])
            if (owner[t] < 0) { dist[t] = 0; owner[t] = i; heap.Enqueue(t, 0); }
    while (heap.Count > 0)
    {
        heap.TryDequeue(out int t, out float d);
        if (d > dist[t]) continue;
        foreach (int x in m.Nb[t])
        {
            float nd = d + Step(t, x);
            if (nd < dist[x]) { dist[x] = nd; owner[x] = owner[t]; came[x] = t; heap.Enqueue(x, nd); }
        }
    }

    // neighbours: the cheapest crossing of each border between two shares
    int k = nodes.Count;
    float[] best = new float[k * k];
    int[] crossA = new int[k * k];
    int[] crossB = new int[k * k];
    for (int i = 0; i < best.Length; i++) best[i] = float.PositiveInfinity;
    for (int t = 0; t < n; t++)
    {
        if (owner[t] < 0) continue;
        foreach (int x in m.Nb[t])
        {
            if (owner[x] < 0 || owner[x] == owner[t] || owner[t] > owner[x]) continue;
            float c = dist[t] + Step(t, x) + dist[x];
            int key = owner[t] * k + owner[x];
            if (c < best[key]) { best[key] = c; crossA[key] = t; crossB[key] = x; }
        }
    }
    int[] Back(int t)
    {
        ImmutableArray<int>.Builder p = ImmutableArray.CreateBuilder<int>();
        for (int x = t; x >= 0; x = came[x]) p.Add(x);
        return p.ToArray();
    }
    float Cost(int a, int b) => best[Math.Min(a, b) * k + Math.Max(a, b)];
    ImmutableArray<StratEdge>.Builder edges = ImmutableArray.CreateBuilder<StratEdge>();
    for (int a = 0; a < k; a++)
        for (int b = a + 1; b < k; b++)
        {
            float c = best[a * k + b];
            if (!(c < float.PositiveInfinity)) continue;
            bool detour = false;
            for (int via = 0; via < k && !detour; via++)
                if (via != a && via != b && Cost(a, via) + Cost(via, b) <= c * DetourSlack) detour = true;
            if (detour) continue;
            int[] fromA = Back(crossA[a * k + b]);
            int[] fromB = Back(crossB[a * k + b]);
            ImmutableArray<int> path = [.. Enumerable.Reverse(fromA), .. fromB];
            int road = 0, wood = 0;
            for (int i = 1; i < path.Length; i++)
            {
                if (RoadLink(path[i - 1], path[i])) road++;
                else if (m.Forest[path[i]]) wood++;
            }
            int steps = Math.Max(1, path.Length - 1);
            string kind = road >= steps * 0.6f ? "road" : wood >= steps * 0.4f ? "forest" : "open";
            edges.Add(new StratEdge(a, b, kind, steps * hm, c, path));
        }

    // the way back to supply, for each side: the cheapest truck route over the ground (not along the pathways) from every hex
    // to one of its supply roads. Trucks go RoadMult on roads and LogOffroadMult off them, forest slower still, climbs cost.
    float TruckStep(int a, int b)
    {
        if (Water(b)) return float.PositiveInfinity;
        float c = RoadLink(a, b) ? hm * TruckRoad : m.Forest[b] ? hm * TruckOff * 1.6f : hm * TruckOff;
        float d = h[b] - h[a];
        return c + (d > 0 ? d * ClimbCost : -d * DescentCost);
    }
    float[][] far = new float[2][];
    int[][] back = new int[2][];
    for (int side = 0; side < 2; side++)
    {
        far[side] = new float[n];
        back[side] = new int[n];
        System.Collections.Generic.PriorityQueue<int, float> q = new System.Collections.Generic.PriorityQueue<int, float>();
        for (int t = 0; t < n; t++) { far[side][t] = float.PositiveInfinity; back[side][t] = -1; }
        foreach (StratNode p in nodes)
            if (p.Kind == "supply" && p.Side == side) { far[side][p.Tile] = 0; q.Enqueue(p.Tile, 0); }
        while (q.Count > 0)
        {
            q.TryDequeue(out int t, out float d);
            if (d > far[side][t]) continue;
            foreach (int x in m.Nb[t])
            {
                float nd = d + TruckStep(x, t); // the truck's way runs from x back to t
                if (nd < far[side][x]) { far[side][x] = nd; back[side][x] = t; q.Enqueue(x, nd); }
            }
        }
    }
    ImmutableArray<int> Route(int side, int t)
    {
        ImmutableArray<int>.Builder p = ImmutableArray.CreateBuilder<int>();
        if (far[side][t] < float.PositiveInfinity)
            for (int x = t; x >= 0; x = back[side][x]) p.Add(x);
        return p.ToImmutable();
    }
    float Reached(float c) => c < float.PositiveInfinity ? c : -1; // JSON has no infinity
    for (int i = 0; i < k; i++)
    {
        int t = nodes[i].Tile;
        int lean = far[0][t] < far[1][t] ? 0 : far[1][t] < far[0][t] ? 1 : -1;
        nodes[i] = nodes[i] with { SupplyPath = [Route(0, t), Route(1, t)], SupplyCost = [Reached(far[0][t]), Reached(far[1][t])], Lean = lean };
    }

    // the starting front: every border between a hex nearer blue supply and one nearer red supply (by truck effort)
    ImmutableArray<int>.Builder front = ImmutableArray.CreateBuilder<int>();
    for (int t = 0; t < n; t++)
    {
        if (!(far[0][t] < float.PositiveInfinity && far[1][t] < float.PositiveInfinity)) continue;
        bool blue = far[0][t] <= far[1][t];
        foreach (int x in m.Nb[t])
        {
            if (x < t || !(far[0][x] < float.PositiveInfinity && far[1][x] < float.PositiveInfinity)) continue;
            if (blue != (far[0][x] <= far[1][x])) { front.Add(t); front.Add(x); }
        }
    }
    return new StrategyMap(nodes.ToImmutable(), edges.ToImmutable(), front.ToImmutable());
}
