// The strategy layer of a map: the points worth fighting over, the positions to shoot at them from, and the supply lines.
//  1st order (Tier 1): the objectives: towns, factories and oil fields (buildings), bridges, and every crossroads
//  (road hexes more than 100 m from any town building where three or more roads meet; touching ones are one crossroads). (Entry roads are points too, tier 0: where supply comes from.)
//  2nd order: for each 1st-order point but crossroads, up to FirePerPoint positions to shoot at it from: hexes FireNear to FireFar from
//  it that see it (line of sight over ground and forest canopy), scored for height above it, a forest edge to shoot out
//  of (forest less), and nearness (the best two always, more only if they score MinScore); Spread apart from the other
//  positions on the same point, Spacing from any other. Of those within SameAngle of each other, seen from the point, only
//  the nearest stays.
//  Assault points (Kind "assault", tier 2): from each 1st-order point, AssaultReach hexes out, the hex closest to it of each
//  continuous forest and of each continuous stretch of higher ground (a terrain level, Elev, above it), with the shortest
//  way in (Approach). Shortest first, an assault whose way in comes within a hex of a kept one's to the same point
//  (outside the point) is culled.
//  3rd order (off for now: StagePerPoint 0): for each 2nd-order position, up to StagePerPoint positions to attack it from,
//  picked the same way, StageNear to StageFar from it and farther out from its 1st-order point than it is.
//  Supply: for each side, every 1st-order point's cheapest truck route over the ground back to one of that side's entry
//  roads (SupplyPath; trucks go TruckRoad on roads and TruckOff off them, forest slower, climbs cost). Water without a
//  bridge cannot be crossed. Territory: each hex goes to the side whose supply a truck reaches more easily, and each point
//  and position to the side its hex is on (Owner).
StrategyMap BuildStrategy(HexMap m, float hm)
{
    const float Spacing = 200, Spread = 500, Canopy = 12;
    const float FireNear = 150, FireFar = 4000, StageNear = 150, StageFar = 600;
    const int FirePerPoint = 4, StagePerPoint = 0; // no 3rd order for now
    const int AssaultReach = 20, MinPatch = 2; // hexes
    const float MinScore = 5;
    const float SameAngle = 20; // degrees
    const float ClimbCost = 8, DescentCost = 2;
    const float TruckRoad = 0.4f, TruckOff = 1.6f; // Config.RoadMult and LogOffroadMult
    int n = m.N;
    if (n == 0) return new StrategyMap(ImmutableArray<StratNode>.Empty, ImmutableArray<int>.Empty);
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
    bool Cross(int t) => m.Road[t] && !m.Bridge[t] && m.Feat[t] == Feature.None && m.Nb[t].Count(x => RoadLink(t, x)) >= 3;
    bool[] crossed = new bool[n];
    for (int t = 0; t < n; t++)
    {
        if (crossed[t] || !Cross(t)) continue;
        System.Collections.Generic.List<int> group = new System.Collections.Generic.List<int> { t };
        crossed[t] = true;
        for (int i = 0; i < group.Count; i++)
            foreach (int x in m.Nb[group[i]]) if (!crossed[x] && Cross(x)) { crossed[x] = true; group.Add(x); }
        if (group.Any(x => taken[x])) continue; // an objective already
        if (group.Any(x => InRadius(m, x, 2).Any(y => m.Feat[y] == Feature.City))) continue; // a town's streets
        int at = group[group.Count / 2];
        nodes.Add(new StratNode(nodes.Count, "crossroads", 1, at, group.Count, h[at], -1, -1, -1, 0, ""));
        foreach (int x in group) taken[x] = true;
    }

    // 2nd and 3rd order: the best positions to shoot at a point from
    int gap = (int)MathF.Ceiling(Spacing / hm);
    int spread = (int)MathF.Ceiling(Spread / hm); // between the positions on one point
    void Positions(int target, int tier, int count, float near, float far, Func<int, bool> allowed)
    {
        int tt = nodes[target].Tile;
        System.Collections.Generic.List<(int Tile, float Score, float Above, string Cover)> found = new System.Collections.Generic.List<(int Tile, float Score, float Above, string Cover)>();
        foreach (int x in InRadius(m, tt, (int)MathF.Ceiling(far / hm)))
        {
            float d = Hdist(m, tt, x) * hm;
            if (d < near || d > far || Water(x) || taken[x] || !allowed(x)) continue;
            float above = h[x] - h[tt];
            bool edge = m.Forest[x] && m.Nb[x].Any(y => !m.Forest[y] && !Water(y));
            string cover = edge ? "forest edge" : above >= 10 ? "high ground" : m.Forest[x] ? "forest" : "open";
            float score = Math.Clamp(above, -20, 100) + (edge ? 30 : m.Forest[x] ? 12 : 0) - d / 250;
            found.Add((x, score, above, cover));
        }
        int added = 0;
        foreach ((int x, float score, float above, string cover) in found.OrderByDescending(f => f.Score).ThenBy(f => f.Tile))
        {
            if (added >= count || (added >= 2 && score < MinScore)) break; // the best two whatever their score, then only good ones
            if (nodes.Any(p => Hdist(m, p.Tile, x) < (p.Target == target ? spread : gap))) continue;
            if (!InSight(tt, x)) continue; // the costly test, only for the best
            nodes.Add(new StratNode(nodes.Count, tier == 2 ? "fire" : "staging", tier, x, 1, h[x], -1, -1, target, above, cover));
            added++;
        }
        // nearest first, a position within SameAngle of a kept one, seen from the point, is culled (and not replaced)
        StratNode[] picked = nodes.Skip(nodes.Count - added).ToArray();
        nodes.Count -= added;
        Vector2 at = HexCenter(m, hm, tt);
        System.Collections.Generic.List<Vector2> kept = new System.Collections.Generic.List<Vector2>();
        foreach (StratNode p in picked.OrderBy(p => Vector2.Distance(HexCenter(m, hm, p.Tile), at)).ThenBy(p => p.Tile))
        {
            Vector2 way = Vector2.Normalize(HexCenter(m, hm, p.Tile) - at);
            if (kept.Any(k => Vector2.Dot(k, way) >= MathF.Cos(SameAngle * MathF.PI / 180))) continue;
            kept.Add(way);
            nodes.Add(p with { Id = nodes.Count });
        }
    }
    int firstEnd = nodes.Count;
    for (int i = 0; i < firstEnd; i++)
        if (nodes[i].Tier == 1 && nodes[i].Kind != "crossroads") Positions(i, 2, FirePerPoint, FireNear, FireFar, _ => true);
    // assault points: from each 1st-order point (its hexes, and buildings spilling over), the ground AssaultReach hexes out.
    // Each continuous forest there gives one assault point, its hex closest to the point; so does each continuous stretch of
    // higher ground (a terrain level, Elev, over the point's centre). Approach: the shortest way in from there to the point.
    for (int target = 0; target < firstEnd; target++)
    {
        if (nodes[target].Tier != 1) continue;
        int tt = nodes[target].Tile;
        System.Collections.Generic.HashSet<int> body = new System.Collections.Generic.HashSet<int>();
        int obj = nodes[target].Obj;
        if (obj >= 0) foreach (int t in m.Objs[obj].Tiles) body.Add(t); else body.Add(tt);
        foreach (int t in body.ToArray()) foreach (int x in m.Nb[t]) if (m.Feat[x] != Feature.None) body.Add(x); // buildings spill over
        int[] steps = new int[n], toward = new int[n];
        for (int t = 0; t < n; t++) { steps[t] = int.MaxValue; toward[t] = -1; }
        System.Collections.Generic.Queue<int> q = new System.Collections.Generic.Queue<int>();
        foreach (int t in body) { steps[t] = 0; q.Enqueue(t); }
        while (q.Count > 0)
        {
            int t = q.Dequeue();
            if (steps[t] >= AssaultReach) continue;
            foreach (int x in m.Nb[t])
                if (!Water(x) && steps[x] == int.MaxValue) { steps[x] = steps[t] + 1; toward[x] = t; q.Enqueue(x); }
        }
        bool Near(int x) => steps[x] != int.MaxValue && !body.Contains(x);
        System.Collections.Generic.List<StratNode> found = new System.Collections.Generic.List<StratNode>();
        int level = m.Elev[tt]; // the hex's terrain level, not the rolling hills over it
        foreach ((string cover, Func<int, bool> kind) in new (string, Func<int, bool>)[] { ("forest", x => m.Forest[x]), ("high ground", x => m.Elev[x] > level) })
        {
            System.Collections.Generic.HashSet<int> seen = new System.Collections.Generic.HashSet<int>();
            foreach (int s in InRadius(m, tt, AssaultReach + 8))
            {
                if (seen.Contains(s) || !Near(s) || !kind(s)) continue;
                int best = s, size = 0;
                System.Collections.Generic.Stack<int> stack = new System.Collections.Generic.Stack<int>();
                stack.Push(s);
                seen.Add(s);
                while (stack.Count > 0)
                {
                    int x = stack.Pop();
                    size++;
                    if (steps[x] < steps[best] || (steps[x] == steps[best] && x < best)) best = x;
                    foreach (int y in m.Nb[x]) if (!seen.Contains(y) && Near(y) && kind(y)) { seen.Add(y); stack.Push(y); }
                }
                if (size < MinPatch) continue;
                ImmutableArray<int>.Builder path = ImmutableArray.CreateBuilder<int>();
                for (int y = best; y >= 0; y = toward[y]) path.Add(y);
                found.Add(new StratNode(0, "assault", 2, best, size, h[best], -1, -1, target, h[best] - h[tt], cover)
                    with { Approach = path.ToImmutable() });
            }
        }
        // shortest first, an assault whose way in comes within a hex of a kept one's (outside the point) is culled
        System.Collections.Generic.List<int[]> kept = new System.Collections.Generic.List<int[]>();
        foreach (StratNode a in found.OrderBy(a => a.Approach.Length).ThenBy(a => a.Tile))
        {
            int[] way = a.Approach.Where(x => !body.Contains(x)).ToArray();
            if (kept.Any(k => k.Any(x => way.Any(y => Hdist(m, x, y) <= 1)))) continue;
            kept.Add(way);
            nodes.Add(a with { Id = nodes.Count });
        }
    }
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
        if (nodes[i].Approach.IsDefault) nodes[i] = nodes[i] with { Approach = [] };
        if (nodes[i].Tier != 1) { nodes[i] = nodes[i] with { SupplyPath = [], SupplyCost = [] }; continue; } // never default: JSON can't write it
        int t = nodes[i].Tile;
        nodes[i] = nodes[i] with { SupplyPath = [Route(0, t), Route(1, t)], SupplyCost = [Reached(far[0][t]), Reached(far[1][t])] };
    }

    // the territory: each hex belongs to the side whose supply a truck reaches more easily (-1: neither reaches it); each
    // point and position belongs to the side its hex does (an entry road to its own side)
    ImmutableArray<int>.Builder territory = ImmutableArray.CreateBuilder<int>(n);
    for (int t = 0; t < n; t++)
    {
        bool a = far[0][t] < float.PositiveInfinity, b = far[1][t] < float.PositiveInfinity;
        territory.Add(a && (!b || far[0][t] <= far[1][t]) ? 0 : b ? 1 : -1);
    }
    for (int i = 0; i < k; i++) nodes[i] = nodes[i] with { Owner = nodes[i].Tier == 0 ? nodes[i].Side : territory[nodes[i].Tile] };

    return new StrategyMap(nodes.ToImmutable(), territory.ToImmutable());
}
