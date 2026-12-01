// The testbed's terrain generator (deterministic from the seed): fBm hills quantised into 5 levels, entry roads on the bottom
// (Blue) and top (Red) edges, rivers flowing downhill into lakes, forests, cities / factories / oil fields, a road network
// with bridges, ramps graded so every objective is reachable, and the objectives.
HexMap GenerateMap(int seed, MapCfg P)
{
    int W = P.W + P.W % 2, H = P.H + P.H % 2, N = W * H;
    var cx = new int[N]; var cz = new int[N]; var col = new int[N]; var row = new int[N];
    for (var r = 0; r < H; r++)
        for (var c = 0; c < W; c++) { var i = r * W + c; col[i] = c; row[i] = r; cx[i] = c - ((r - (r & 1)) >> 1); cz[i] = r; }
    int[][] D = [[1, 0], [1, -1], [0, -1], [-1, 0], [-1, 1], [0, 1]];
    var nbB = ImmutableArray.CreateBuilder<ImmutableArray<int>>(N);
    for (var i = 0; i < N; i++)
    {
        var a = ImmutableArray.CreateBuilder<int>();
        foreach (var d in D) { var j = CubeIdx(W, H, cx[i] + d[0], cz[i] + d[1]); if (j >= 0) a.Add(j); }
        nbB.Add(a.ToImmutable());
    }
    var nb = nbB.MoveToImmutable();
    var elev = new byte[N]; var forest = new bool[N]; var river = new bool[N]; var road = new bool[N]; var bridge = new bool[N];
    var lake = new bool[N]; var feat = new Feature[N];
    var grid = new HexMap(W, H, N, [.. cx], [.. cz], [.. col], [.. row], nb, [.. elev], [.. forest], [.. river], [.. lake], [.. bridge],
        [.. road], [.. feat], ImmutableHashSet<long>.Empty, [], [], [], []);
    int Hd(int a, int b) => Hdist(grid, a, b);

    // mulberry32, as in the testbed
    var state = unchecked((uint)(seed * 7919 + 13));
    double Rng()
    {
        unchecked
        {
            state += 0x6D2B79F5;
            var t = (state ^ (state >> 15)) * (1 | state);
            t = (t + ((t ^ (t >> 7)) * (61 | t))) ^ t;
            return (t ^ (t >> 14)) / 4294967296.0;
        }
    }
    Func<double, double, double> MakeNoise()
    {
        const int Q = 64;
        var g = new double[Q * Q];
        for (var i = 0; i < g.Length; i++) g[i] = Rng();
        double At(int x, int y) => g[((y % Q + Q) % Q) * Q + ((x % Q + Q) % Q)];
        double Sm(double t) => t * t * (3 - 2 * t);
        return (x, y) =>
        {
            int xi = (int)Math.Floor(x), yi = (int)Math.Floor(y);
            double xf = Sm(x - xi), yf = Sm(y - yi), a = At(xi, yi), b = At(xi + 1, yi), c = At(xi, yi + 1), d = At(xi + 1, yi + 1);
            return a + (b - a) * xf + (c - a) * yf + (a - b - c + d) * xf * yf;
        };
    }
    double Fbm(Func<double, double, double> n, double x, double y, int o)
    {
        double a = 1, f = 1, s = 0, t = 0;
        for (var i = 0; i < o; i++) { s += a * n(x * f + i * 17.3, y * f + i * 9.1); t += a; a *= .5; f *= 2; }
        return s / t;
    }
    var n1 = MakeNoise();
    var n2 = MakeNoise();

    // 1. elevation by quantile
    var raw = new double[N]; var fr = new double[N];
    for (var i = 0; i < N; i++)
    {
        double x = col[i] + 0.5 * (row[i] & 1), y = row[i] * 0.866;
        raw[i] = Fbm(n1, x * P.ElevFreq, y * P.ElevFreq, 4);
        fr[i] = Fbm(n2, x * P.ForestFreq + 50, y * P.ForestFreq, 3);
    }
    var so = raw.Order().ToArray();
    double Q(double p) => so[Math.Min(N - 1, (int)Math.Floor(p * N))];
    double t1 = Q(P.PFlat), t2 = Q(P.PFlat + P.PH1), t3 = Q(P.PFlat + P.PH1 + P.PH2), t4 = Q(P.PFlat + P.PH1 + P.PH2 + P.PH3);
    for (var i = 0; i < N; i++) { var v = raw[i]; elev[i] = (byte)(v < t1 ? 0 : v < t2 ? 1 : v < t3 ? 2 : v < t4 ? 3 : 4); }

    // 2. entry roads: Blue (0) on the bottom edge, Red (1) on the top edge
    var nE = Math.Max(1, P.Entries);
    int[] PickCols()
    {
        var a = new int[nE];
        for (var k = 0; k < nE; k++)
        {
            var f = (k + 0.5) / nE + (Rng() - 0.5) * 0.5 / nE;
            a[k] = Math.Max(2, Math.Min(W - 3, (int)Math.Round(f * W)));
        }
        return a;
    }
    var top = PickCols();
    var bot = PickCols().Select(c => (H - 1) * W + c).ToArray();
    int[] bases = [.. top, .. bot];
    bool NearEntry(int i, int d) => bases.Any(e => Hd(e, i) < d);
    foreach (var b in bases)
        foreach (var t in InRadius(grid, b, 3))
        {
            var d = Hd(b, t);
            elev[t] = (byte)Math.Min(elev[t], d <= 1 ? 0 : d <= 2 ? 1 : 2);
        }

    // 3. rivers flow downhill with momentum toward a random heading; trapped in a hollow they may pool into a lake
    bool OnEdge(int t) => row[t] == 0 || row[t] == H - 1 || col[t] == 0 || col[t] == W - 1;
    (double X, double Y) Pxy(int t) => (col[t] + 0.5 * (row[t] & 1), row[t] * 0.866);
    int[] MakeLake(int at)
    {
        var size = P.LakeMin + (int)Math.Floor(Rng() * (P.LakeMax - P.LakeMin + 1));
        var lk = ImmutableArray.CreateBuilder<int>();
        lk.Add(at);
        var inL = new bool[N];
        inL[at] = true; river[at] = true; lake[at] = true;
        var front = ImmutableDictionary.CreateBuilder<int, double>();
        var order = ImmutableArray.CreateBuilder<int>(); // insertion order, like the testbed's Map
        void Push(int t)
        {
            foreach (var n in nb[t])
                if (!inL[n] && !NearEntry(n, 5) && !OnEdge(n))
                {
                    if (!front.ContainsKey(n)) order.Add(n);
                    front[n] = elev[n] + Rng() * 0.9;
                }
        }
        Push(at);
        while (lk.Count < size && front.Count > 0)
        {
            int best = -1; var bv = 1e9;
            foreach (var t in order) if (front[t] < bv) { bv = front[t]; best = t; }
            front.Remove(best);
            order.Remove(best);
            inL[best] = true; lk.Add(best); river[best] = true; lake[best] = true;
            Push(best);
        }
        return lk.ToArray();
    }
    void Flow(int start)
    {
        var cur = start;
        var hasPrev = false;
        double pdx = 0, pdy = 0;
        var ang = Rng() * Math.PI * 2;
        double hx = Math.Cos(ang), hy = Math.Sin(ang);
        var seen = new bool[N];
        seen[cur] = true; river[cur] = true;
        var lakes = 0;
        for (var st = 0; st < 500; st++)
        {
            if (OnEdge(cur)) break;
            var (cx0, cy0) = Pxy(cur);
            int best = -1; var bs = 1e9; var allUp = true;
            foreach (var n in nb[cur])
            {
                if (seen[n]) continue;
                var (nx2, ny2) = Pxy(n);
                double dx = nx2 - cx0, dy = ny2 - cy0;
                if (elev[n] <= elev[cur]) allUp = false;
                var sc = elev[n] * 2.2 - 0.9 * (dx * hx + dy * hy) + Rng() * 1.3;
                if (hasPrev) sc -= 0.6 * (dx * pdx + dy * pdy);
                if (NearEntry(n, 5)) sc += 60;
                if (sc < bs) { bs = sc; best = n; }
            }
            if (best < 0) break;
            if (allUp && lakes < 2 && Rng() < P.LakeChance)
            {
                var L = MakeLake(cur);
                lakes++;
                if (Rng() < 0.45) break;
                int outT = -1; var od = -1e9;
                foreach (var t in L) { var (x, y) = Pxy(t); var dd = x * hx + y * hy; if (dd > od) { od = dd; outT = t; } }
                foreach (var t in L) seen[t] = true;
                cur = outT;
                continue;
            }
            if (river[best] && !seen[best]) break; // joined another river
            var (bx, by) = Pxy(best);
            pdx = bx - cx0; pdy = by - cy0; hasPrev = true;
            seen[best] = true; river[best] = true; cur = best;
            if (lakes < 2 && st > 8 && elev[cur] == 0 && Rng() < 0.025) { var L = MakeLake(cur); lakes++; foreach (var t in L) seen[t] = true; }
        }
    }
    for (var k = 0; k < P.Rivers; k++)
    {
        var start = -1;
        for (var tries = 0; tries < 400; tries++)
        {
            var i = (int)Math.Floor(Rng() * N);
            if (river[i] || NearEntry(i, 7) || OnEdge(i)) continue;
            if (nb[i].Any(n => river[n])) continue;
            start = i;
            if (elev[i] >= 2) break;
        }
        if (start >= 0) Flow(start);
    }
    for (var pass = 0; pass < 2; pass++)
        for (var i = 0; i < N; i++)
            if (river[i] && !lake[i] && nb[i].Count(n => lake[n]) >= 3) lake[i] = true;
    for (var i = 0; i < N; i++) if (river[i]) elev[i] = Math.Min(elev[i], (byte)1);

    // 4. forests by quantile
    var fs = fr.OrderDescending().ToArray();
    var ft = fs[(int)Math.Floor(P.ForestFrac * N)];
    for (var i = 0; i < N; i++) if (fr[i] > ft && !river[i] && !NearEntry(i, 3)) forest[i] = true;

    // 5. points of interest
    var pois = ImmutableArray.CreateBuilder<int>();
    void Add(int i, Feature type) { feat[i] = type; forest[i] = false; river[i] = false; pois.Add(i); }
    bool OkSite(int i, int minD) => !river[i] && feat[i] == Feature.None && elev[i] <= 2 && !NearEntry(i, 6) && pois.All(p => Hd(p, i) >= minD);
    void Place(Feature type, int count, int minD, Func<int, bool> extra)
    {
        var placed = 0;
        for (var tries = 0; tries < 6000 && placed < count; tries++)
        {
            var i = (int)Math.Floor(Rng() * N);
            if (!OkSite(i, minD) || !extra(i)) continue;
            Add(i, type);
            placed++;
            if (type == Feature.City)
            {
                var ext = (int)Math.Floor(Rng() * 3);
                var nbs = ImmutableArray.CreateBuilder<int>();
                foreach (var j in nb[i]) if (!river[j] && feat[j] == Feature.None && elev[j] <= 2) nbs.Add(j);
                for (var k = 0; k < ext && nbs.Count > 0; k++)
                {
                    var idx = (int)Math.Floor(Rng() * nbs.Count);
                    var j = nbs[idx];
                    nbs.RemoveAt(idx);
                    Add(j, Feature.City);
                }
            }
        }
    }
    Place(Feature.City, P.Cities, 6, _ => true);
    Place(Feature.Factory, P.Factories, 2, i => pois.Any(p => feat[p] == Feature.City && Hd(p, i) >= 2 && Hd(p, i) <= 3) && !pois.Any(p => feat[p] == Feature.Factory && Hd(p, i) < 6));
    Place(Feature.Oil, P.Oil, 4, i => elev[i] <= 1 && !pois.Any(p => feat[p] == Feature.City && Hd(p, i) < 4));
    foreach (var e in bases) { feat[e] = Feature.Entry; forest[e] = false; river[e] = false; }

    // 6. roads connect every entry and objective (A* preferring flat open ground and existing roads); river crossings become bridges
    float RCost(int a, int b)
    {
        if (road[b]) return 0.25f;
        var c = 1 + 2 * Math.Abs(elev[b] - elev[a]) + 0.3f * elev[b];
        if (forest[b]) c += 1.5f;
        if (river[b]) c += lake[b] ? 30 : 5;
        return c;
    }
    var roadE = ImmutableArray.CreateBuilder<long>(); // insertion order matters for grading
    var roadSet = ImmutableHashSet.CreateBuilder<long>();
    void AddE(int a, int b) { var k = (long)Math.Min(a, b) * N + Math.Max(a, b); if (roadSet.Add(k)) roadE.Add(k); }
    var e0 = top[0];
    road[e0] = true;
    var conn = ImmutableArray.CreateBuilder<int>();
    conn.Add(e0);
    var targets = pois.Distinct().Concat(bases.Where(e => e != e0)).OrderBy(t => Hd(t, e0)).ToArray();
    foreach (var t in targets)
    {
        if (road[t]) continue;
        var near = conn[0];
        foreach (var c in conn) if (Hd(c, t) < Hd(near, t)) near = c;
        var path = AStar(grid, t, x => road[x], near, RCost, 0.25f, 80000);
        road[t] = true;
        conn.Add(t);
        if (path is not null)
        {
            var prev = t;
            foreach (var x in path) { road[x] = true; conn.Add(x); AddE(prev, x); prev = x; }
        }
    }
    for (var i = 0; i < N; i++) if (road[i]) { forest[i] = false; if (river[i]) bridge[i] = true; }

    // 7. grading: ramps so no road step exceeds one level, then tracks to any objective cut off by steep steps
    int Lv(int t) => river[t] && !bridge[t] ? -1 : elev[t];
    void Lower(int t) { if (elev[t] > 0) elev[t]--; }
    void GradeEdge(int a, int b)
    {
        var k = 0;
        while (Math.Abs(Lv(a) - Lv(b)) > 1 && k++ < 6)
        {
            if (Lv(a) > Lv(b)) Lower(a); else Lower(b);
            if (Lv(a) == -1 || Lv(b) == -1) { var hi = Lv(a) > Lv(b) ? a : b; if (elev[hi] > 0) elev[hi] = 0; }
        }
    }
    for (var pass = 0; pass < 8; pass++)
    {
        var bad = 0;
        foreach (var k in roadE) { int a = (int)(k / N), b = (int)(k % N); if (Math.Abs(Lv(a) - Lv(b)) > 1) { GradeEdge(a, b); bad++; } }
        if (bad == 0) break;
    }
    bool[] ReachFrom(int[] starts)
    {
        var seen = new bool[N];
        var q = ImmutableArray.CreateBuilder<int>();
        foreach (var s0 in starts) { seen[s0] = true; q.Add(s0); }
        for (var i = 0; i < q.Count; i++)
        {
            var t = q[i];
            foreach (var n in nb[t]) if (!seen[n] && !(river[n] && !bridge[n]) && Math.Abs(Lv(n) - Lv(t)) <= 1) { seen[n] = true; q.Add(n); }
        }
        return seen;
    }
    for (var it = 0; it < 6; it++)
    {
        var seen = ReachFrom(bases);
        var cut = pois.Distinct().Concat(bases).Where(t => !seen[t]).ToArray();
        if (cut.Length == 0) break;
        foreach (var t in cut)
        {
            var path = AStar(grid, t, x => seen[x], bases[0], (a, b) => river[b] && !bridge[b] ? float.PositiveInfinity : 1 + Math.Abs(Lv(a) - Lv(b)), 1, 40000);
            if (path is null) continue;
            var prev = t;
            foreach (var x in path) { GradeEdge(prev, x); prev = x; }
        }
    }
    var poiList = pois.Distinct().Where(p => feat[p] != Feature.None && feat[p] != Feature.Entry).ToImmutableArray();

    // 8. objectives: city clusters, factories, oil fields, bridge clusters, junctions (≥ 3 road links), entry roads
    var objs = ImmutableArray.CreateBuilder<Objective>();
    var taken = new bool[N];
    void PushObj(ObjKind kind, int[] tiles, int home)
    {
        int c = tiles[0], bsum = int.MaxValue;
        foreach (var t in tiles) { var d = tiles.Sum(u => Hd(t, u)); if (d < bsum) { bsum = d; c = t; } }
        objs.Add(new Objective(objs.Count, kind, [.. tiles], c, home));
    }
    int[] Grow(int p, Func<int, bool> pred)
    {
        var cl = ImmutableArray.CreateBuilder<int>();
        cl.Add(p); taken[p] = true;
        for (var i = 0; i < cl.Count; i++) foreach (var n in nb[cl[i]]) if (!taken[n] && pred(n)) { taken[n] = true; cl.Add(n); }
        return cl.ToArray();
    }
    var roadEdges = roadSet.ToImmutable();
    bool HasRoad(int a, int b) => roadEdges.Contains((long)Math.Min(a, b) * N + Math.Max(a, b));
    foreach (var p in poiList)
    {
        if (taken[p]) continue;
        if (feat[p] == Feature.City) PushObj(ObjKind.City, Grow(p, n => feat[n] == Feature.City), -1);
        else if (feat[p] == Feature.Factory) { taken[p] = true; PushObj(ObjKind.Factory, [p], -1); }
        else if (feat[p] == Feature.Oil) { taken[p] = true; PushObj(ObjKind.Oil, [p], -1); }
    }
    for (var i = 0; i < N; i++) if (bridge[i] && !taken[i]) PushObj(ObjKind.Bridge, Grow(i, n => bridge[n]), -1);
    for (var i = 0; i < N; i++)
        if (road[i] && feat[i] == Feature.None && !bridge[i] && nb[i].Count(n => HasRoad(i, n)) >= 3 &&
            !objs.Any(o => Hd(o.Center, i) < 3) && bases.All(e => Hd(i, e) > 3))
            PushObj(ObjKind.Junction, [i], -1);
    foreach (var e in bot) PushObj(ObjKind.Entry, [e], 0);
    foreach (var e in top) PushObj(ObjKind.Entry, [e], 1);
    var objAt = Enumerable.Repeat(-1, N).ToArray();
    foreach (var o in objs) foreach (var t in o.Tiles) objAt[t] = o.Id;

    return new HexMap(W, H, N, [.. cx], [.. cz], [.. col], [.. row], nb, [.. elev], [.. forest], [.. river], [.. lake], [.. bridge],
        [.. road], [.. feat], roadEdges, [[.. bot], [.. top]], poiList, objs.ToImmutable(), [.. objAt]);
}
