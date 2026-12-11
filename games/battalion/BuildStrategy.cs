// The strategy layer of a map: the points worth fighting over, the positions to shoot at them from, and the supply lines.
//  1st order (Tier 1): the objectives: towns, factories and oil fields (buildings), bridges and crossroads, and every other
//  road junction CrossSpacing from the rest. (Entry roads are points too, tier 0: where supply comes from.)
//  2nd order: for each 1st-order point, up to FirePerPoint positions to shoot at it from: hexes FireNear to FireFar from
//  it that see it (line of sight over ground and forest canopy), scored for height above it, a forest edge to shoot out
//  of (forest less), and nearness (the best two always, more only if they score MinScore); Spread apart from the other
//  positions on the same point, Spacing from any other.
//  Assault points (Kind "assault", tier 2): for each 1st-order point, where each patch of cover (forest, or ground out of
//  sight of its edge) within AssaultFar of a walk comes closest to it, the walk in to its edge (Approach); patches whose
//  assault comes in where another's does, from much the same way, are redundant, so the ground decides how many.
//  3rd order (off for now: StagePerPoint 0): for each 2nd-order position, up to StagePerPoint positions to attack it from,
//  picked the same way, StageNear to StageFar from it and farther out from its 1st-order point than it is.
//  Supply: for each side, every 1st-order point's cheapest truck route over the ground back to one of that side's entry
//  roads (SupplyPath; trucks go TruckRoad on roads and TruckOff off them, forest slower, climbs cost). Water without a
//  bridge cannot be crossed.
StrategyMap BuildStrategy(HexMap m, float hm)
{
    const float CrossSpacing = 300, Spacing = 200, Spread = 500, Canopy = 12;
    const float FireNear = 150, FireFar = 4000, StageNear = 150, StageFar = 600;
    const int FirePerPoint = 4, StagePerPoint = 0; // no 3rd order for now
    const float AssaultFar = 600, AssaultSame = 150, AssaultAngle = 45, DefiladeMargin = 3;
    const int MinPatch = 2;
    const float MinScore = 5;
    const float ClimbCost = 8, DescentCost = 2;
    const float TruckRoad = 0.4f, TruckOff = 1.6f; // Config.RoadMult and LogOffroadMult
    int n = m.N;
    if (n == 0) return new StrategyMap(ImmutableArray<StratNode>.Empty);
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

    // how far the line of sight from 2 m over hex a to 2 m over hex x is blocked by ground and canopy (m; below 0: clear)
    float SightBlock(int a, int x)
    {
        int steps = Hdist(m, a, x) * 2;
        float block = float.NegativeInfinity;
        if (steps <= 2) return block;
        Vector2 pa = HexCenter(m, hm, a), px = HexCenter(m, hm, x);
        float ea = h[a] + 2, ex = h[x] + 2;
        for (int s = 1; s < steps; s++)
        {
            float f = s / (float)steps;
            Vector2 p = Vector2.Lerp(pa, px, f);
            int at = HexAt(m, hm, p.X, p.Y);
            if (at == a || at == x) continue;
            block = Math.Max(block, h[at] + (m.Forest[at] ? Canopy : 0) - (ea + (ex - ea) * f));
        }
        return block;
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
    }
    int firstEnd = nodes.Count;
    for (int i = 0; i < firstEnd; i++)
        if (nodes[i].Tier == 1) Positions(i, 2, FirePerPoint, FireNear, FireFar, _ => true);
    // assault points: for each 1st-order point, the places to assault it from. The walk in is measured to its edge (the
    // nearest hex of it: where the assault enters), from every hex around. Cover is forest, or ground that hides a man
    // standing (the point's edge, where the walk enters, can't see him by DefiladeMargin metres); the cover around a point
    // falls into patches, and each patch's hex with the shortest walk in is where an assault from that patch starts: the
    // last cover before the dash. Patches farther than AssaultFar to walk are too far; of the rest, nearest first, a patch
    // whose assault comes in on the same stretch of edge (AssaultSame metres) from much the same direction (AssaultAngle) as
    // one already taken is redundant. So the ground decides how many assaults a point has.
    for (int target = 0; target < firstEnd; target++)
    {
        if (nodes[target].Tier != 1) continue;
        int tt = nodes[target].Tile;
        System.Collections.Generic.HashSet<int> body = new System.Collections.Generic.HashSet<int>();
        int obj = nodes[target].Obj;
        if (obj >= 0) foreach (int t in m.Objs[obj].Tiles) body.Add(t); else body.Add(tt);
        foreach (int t in body.ToArray()) foreach (int x in m.Nb[t]) if (m.Feat[x] != Feature.None) body.Add(x); // buildings spill over
        float[] walk = new float[n];
        int[] toward = new int[n], entry = new int[n];
        for (int t = 0; t < n; t++) { walk[t] = float.PositiveInfinity; toward[t] = -1; entry[t] = -1; }
        System.Collections.Generic.PriorityQueue<int, float> q = new System.Collections.Generic.PriorityQueue<int, float>();
        foreach (int t in body) { walk[t] = 0; entry[t] = t; q.Enqueue(t, 0); }
        while (q.Count > 0)
        {
            q.TryDequeue(out int t, out float d);
            if (d > walk[t] || d > AssaultFar) continue;
            foreach (int x in m.Nb[t])
            {
                if (Water(x)) continue;
                float climb = h[t] - h[x]; // walking from x into t
                float step = hm * (m.Forest[x] ? 1.3f : 1) + (climb > 0 ? climb * 3 : -climb);
                if (d + step < walk[x]) { walk[x] = d + step; toward[x] = t; entry[x] = entry[t]; q.Enqueue(x, walk[x]); }
            }
        }
        // cover: hexes outside the point, one hex clear of it, in reach
        bool Cover(int x) => !body.Contains(x) && !m.Nb[x].Any(body.Contains) && walk[x] <= AssaultFar && !Water(x)
            && (m.Forest[x] || SightBlock(entry[x], x) >= DefiladeMargin);
        System.Collections.Generic.Dictionary<int, bool> cover = new System.Collections.Generic.Dictionary<int, bool>();
        bool IsCover(int x) { if (!cover.TryGetValue(x, out bool c)) { c = walk[x] <= AssaultFar && Cover(x); cover[x] = c; } return c; }
        System.Collections.Generic.HashSet<int> seen = new System.Collections.Generic.HashSet<int>();
        System.Collections.Generic.List<(int Start, int Size, bool Forest)> patches = new System.Collections.Generic.List<(int Start, int Size, bool Forest)>();
        foreach (int s in InRadius(m, tt, (int)MathF.Ceiling(AssaultFar / hm) + 8))
        {
            if (seen.Contains(s) || !(walk[s] <= AssaultFar) || !IsCover(s)) continue;
            int best = s, size = 0;
            bool forest = false;
            System.Collections.Generic.Stack<int> stack = new System.Collections.Generic.Stack<int>();
            stack.Push(s);
            seen.Add(s);
            while (stack.Count > 0)
            {
                int x = stack.Pop();
                size++;
                forest |= m.Forest[x];
                if (walk[x] < walk[best]) best = x;
                foreach (int y in m.Nb[x]) if (!seen.Contains(y) && walk[y] <= AssaultFar && IsCover(y)) { seen.Add(y); stack.Push(y); }
            }
            if (size >= MinPatch) patches.Add((best, size, forest));
        }
        System.Collections.Generic.List<(int Start, int Entry)> taken2 = new System.Collections.Generic.List<(int Start, int Entry)>();
        foreach ((int start, int size, bool forest) in patches.OrderBy(p => walk[p.Start]).ThenBy(p => p.Start))
        {
            int e = entry[start];
            Vector2 dir = HexCenter(m, hm, start) - HexCenter(m, hm, e);
            bool redundant = taken2.Any(a =>
            {
                if (Hdist(m, a.Entry, e) * hm > AssaultSame) return false;
                Vector2 other = HexCenter(m, hm, a.Start) - HexCenter(m, hm, a.Entry);
                float cos = Vector2.Dot(Vector2.Normalize(dir), Vector2.Normalize(other));
                return cos >= MathF.Cos(AssaultAngle * MathF.PI / 180) || Hdist(m, a.Start, start) * hm < AssaultSame;
            });
            if (redundant) continue;
            taken2.Add((start, e));
            ImmutableArray<int>.Builder path = ImmutableArray.CreateBuilder<int>();
            for (int y = start; y >= 0; y = toward[y]) path.Add(y);
            nodes.Add(new StratNode(nodes.Count, "assault", 2, start, size, h[start], -1, -1, target, h[start] - h[tt], forest ? "forest" : "dead ground")
                with { Approach = path.ToImmutable() });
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

    return new StrategyMap(nodes.ToImmutable());
}
