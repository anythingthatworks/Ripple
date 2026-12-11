// The strategy layer of a map: the points worth fighting over, the positions to fight for them from, and the ways between.
//  1st order (Tier 1): the objectives: towns, factories and oil fields (buildings), bridges and crossroads, and every other
//  road junction CrossSpacing from the rest. (Entry roads are points too, tier 0: where supply comes from.)
//  2nd order: for each 1st-order point, up to FirePerPoint positions to shoot at it from: hexes FireNear to FireFar from
//  it that see it (line of sight over ground and forest canopy), scored for height above it, a forest edge to shoot out
//  of (forest less), and nearness (the best two always, more only if they score MinScore); none closer than Spacing to
//  another position.
//  3rd order (off for now: StagePerPoint 0): for each 2nd-order position, up to StagePerPoint positions to attack it from, picked the same way, StageNear
//  to StageFar from it and farther out from its 1st-order point than it is.
//  Attacks (Attacks) flow inward: from each 3rd-order position to its 2nd-order one, and from each 2nd-order position to
//  its 1st-order point, each the approach that keeps most out of sight of where it goes (behind ground, in forest, on
//  higher ground): being seen costs most within AttackNear, nothing beyond AttackFar, less in forest and on higher ground.
//  Supply: for each side, every point's cheapest truck route over the ground back to one of that side's entry roads
//  (SupplyPath; trucks go TruckRoad on roads and TruckOff off them, forest slower, climbs cost), the side whose supply is
//  easier to reach (Lean), and the starting front (Front): the borders between ground nearer one side's supply and the
//  other's. Water without a bridge cannot be crossed.
StrategyMap BuildStrategy(HexMap m, float hm)
{
    const float CrossSpacing = 300, Spacing = 200, Canopy = 12;
    const float FireNear = 150, FireFar = 2000, StageNear = 150, StageFar = 600;
    const int FirePerPoint = 4, StagePerPoint = 0; // no 3rd order for now
    const float MinScore = 5;
    const float ClimbCost = 8, DescentCost = 2;
    const float TruckRoad = 0.4f, TruckOff = 1.6f; // Config.RoadMult and LogOffroadMult
    const float AttackNear = 1000, AttackFar = 2000, ExposeCost = 6;
    int n = m.N;
    if (n == 0) return new StrategyMap(ImmutableArray<StratNode>.Empty, ImmutableArray<int>.Empty, ImmutableArray<StratAttack>.Empty);
    float[] h = new float[n];
    for (int t = 0; t < n; t++) h[t] = HexHeight(m, hm, t);
    bool Water(int t) => m.Lake[t] || (m.River[t] && !m.Bridge[t]);
    bool RoadLink(int a, int b) => m.RoadEdges.Contains((long)Math.Min(a, b) * n + Math.Max(a, b));
    bool InSight(int target, int x)
    {
        int steps = Hdist(m, target, x) * 2;
        if (steps <= 2) return true;
        Vector2 a = HexCenter(m, hm, target), b = HexCenter(m, hm, x);
        float ea = h[target] + 2, eb = h[x] + 2;
        for (int s = 1; s < steps; s++)
        {
            float f = s / (float)steps;
            Vector2 p = Vector2.Lerp(a, b, f);
            int at = HexAt(m, hm, p.X, p.Y);
            if (at == target || at == x) continue;
            float top = h[at] + (m.Forest[at] ? Canopy : 0);
            if (top > ea + (eb - ea) * f) return false;
        }
        return true;
    }

    // 1st order: the objectives, and the other crossroads
    ImmutableArray<StratNode>.Builder nodes = ImmutableArray.CreateBuilder<StratNode>();
    bool[] taken = new bool[n]; // hexes of 1st-order points: no position stands in one
    foreach (Objective o in m.Objs)
    {
        string kind = o.Kind switch
        {
            ObjKind.City => "town", ObjKind.Factory => "factory", ObjKind.Oil => "oil",
            ObjKind.Bridge => "bridge", ObjKind.Junction => "crossroads", _ => "supply",
        };
        bool entry = o.Kind == ObjKind.Entry;
        nodes.Add(new StratNode(nodes.Count, kind, entry ? 0 : 1, o.Center, o.Tiles.Length, h[o.Center], o.Id, entry ? o.Home : -1, -1, 0, ""));
        if (!entry) foreach (int t in o.Tiles) taken[t] = true;
    }
    int crossGap = (int)MathF.Ceiling(CrossSpacing / hm);
    for (int t = 0; t < n; t++)
    {
        if (!m.Road[t] || m.Bridge[t] || m.Feat[t] != Feature.None || m.Nb[t].Count(x => RoadLink(t, x)) < 3) continue;
        if (nodes.Any(p => Hdist(m, p.Tile, t) < crossGap)) continue;
        nodes.Add(new StratNode(nodes.Count, "crossroads", 1, t, 1, h[t], -1, -1, -1, 0, ""));
        taken[t] = true;
    }

    // 2nd and 3rd order: the best positions to shoot at a point from
    int gap = (int)MathF.Ceiling(Spacing / hm);
    void Positions(int target, int tier, int count, float near, float far, Func<int, bool> allowed)
    {
        int tt = nodes[target].Tile;
        System.Collections.Generic.List<(int Tile, float Score, float Above, string Cover)> found = new System.Collections.Generic.List<(int Tile, float Score, float Above, string Cover)>();
        foreach (int x in InRadius(m, tt, (int)MathF.Ceiling(far / hm)))
        {
            float d = Hdist(m, tt, x) * hm;
            if (d < near || d > far || Water(x) || taken[x] || !allowed(x) || !InSight(tt, x)) continue;
            float above = h[x] - h[tt];
            bool edge = m.Forest[x] && m.Nb[x].Any(y => !m.Forest[y] && !Water(y));
            string cover = edge ? "forest edge" : above >= 10 ? "high ground" : m.Forest[x] ? "forest" : "open";
            float score = Math.Clamp(above, -20, 40) + (edge ? 30 : m.Forest[x] ? 12 : 0) - d / 200;
            found.Add((x, score, above, cover));
        }
        int added = 0;
        foreach ((int x, float score, float above, string cover) in found.OrderByDescending(f => f.Score).ThenBy(f => f.Tile))
        {
            if (added >= count || (added >= 2 && score < MinScore)) break; // the best two whatever their score, then only good ones
            if (nodes.Any(p => Hdist(m, p.Tile, x) < gap)) continue;
            nodes.Add(new StratNode(nodes.Count, tier == 2 ? "fire" : "staging", tier, x, 1, h[x], -1, -1, target, above, cover));
            added++;
        }
    }
    int firstEnd = nodes.Count;
    for (int i = 0; i < firstEnd; i++)
        if (nodes[i].Tier == 1) Positions(i, 2, FirePerPoint, FireNear, FireFar, _ => true);
    int secondEnd = nodes.Count;
    for (int i = firstEnd; i < secondEnd && StagePerPoint > 0; i++)
    {
        int home = nodes[nodes[i].Target].Tile, from = Hdist(m, home, nodes[i].Tile);
        Positions(i, 3, StagePerPoint, StageNear, StageFar, x => Hdist(m, home, x) > from + 1); // farther out than i
    }
    int k = nodes.Count;

    // the way back to supply, for each side: the cheapest truck route from every hex to one of its entry roads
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

    // attacks, inward: 3rd order to 2nd, 2nd to 1st, each out of sight of where it goes as much as it can be
    int farHex = (int)MathF.Ceiling(AttackFar / hm);
    ImmutableArray<StratAttack>.Builder attacks = ImmutableArray.CreateBuilder<StratAttack>();
    for (int target = 0; target < k; target++)
    {
        int tt = nodes[target].Tile;
        System.Collections.Generic.List<int> from = new System.Collections.Generic.List<int>();
        for (int i = 0; i < k; i++) if (nodes[i].Target == target) from.Add(i);
        if (from.Count == 0) continue;
        float[] expose = new float[n]; // how much being in this hex shows to the target, 0..1, weighted by nearness
        foreach (int x in InRadius(m, tt, farHex))
        {
            float d = Hdist(m, tt, x) * hm;
            float near = d <= AttackNear ? 1 : Math.Max(0, (AttackFar - d) / (AttackFar - AttackNear));
            if (near <= 0 || !InSight(tt, x)) continue;
            expose[x] = near * (m.Forest[x] ? 0.15f : 1) * (h[x] > h[tt] + 5 ? 0.6f : 1);
        }
        float[] cost = new float[n]; // the effort of the way from a hex to the target
        int[] toward = new int[n];
        for (int t = 0; t < n; t++) { cost[t] = float.PositiveInfinity; toward[t] = -1; }
        System.Collections.Generic.PriorityQueue<int, float> q = new System.Collections.Generic.PriorityQueue<int, float>();
        cost[tt] = 0;
        q.Enqueue(tt, 0);
        while (q.Count > 0)
        {
            q.TryDequeue(out int t, out float d);
            if (d > cost[t]) continue;
            foreach (int x in m.Nb[t])
            {
                if (Water(x)) continue;
                float climb = h[t] - h[x]; // walking from x into t
                float step = hm * (m.Forest[x] ? 1.3f : 1) * (1 + ExposeCost * expose[x]) + (climb > 0 ? climb * 3 : -climb);
                if (d + step < cost[x]) { cost[x] = d + step; toward[x] = t; q.Enqueue(x, cost[x]); }
            }
        }
        foreach (int f in from)
        {
            int ft = nodes[f].Tile;
            if (!(cost[ft] < float.PositiveInfinity)) continue;
            ImmutableArray<int>.Builder path = ImmutableArray.CreateBuilder<int>();
            float exposed = 0;
            for (int x = ft; x >= 0; x = toward[x]) { path.Add(x); if (expose[x] >= 0.5f) exposed += hm; }
            attacks.Add(new StratAttack(f, target, nodes[f].Lean, nodes[f].Tier == 3 ? "approach" : "assault", cost[ft], exposed, path.ToImmutable()));
        }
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
    return new StrategyMap(nodes.ToImmutable(), front.ToImmutable(), attacks.ToImmutable());
}
