// The testbed's terrain generator (deterministic from the seed): fBm hills quantised into 5 levels, entry roads on the bottom
// (Blue) and top (Red) edges, rivers flowing downhill into lakes, forests, cities / factories / oil fields, a road network
// with bridges, ramps graded so every objective is reachable, and the objectives.
HexMap GenerateMap(int seed, MapCfg P)
{
    int W = P.W + P.W % 2, H = P.H + P.H % 2, N = W * H, S = Math.Max(1, P.Scale);
    int[] cx = new int[N]; int[] cz = new int[N]; int[] col = new int[N]; int[] row = new int[N];
    for (int r = 0; r < H; r++)
        for (int c = 0; c < W; c++) { int i = r * W + c; col[i] = c; row[i] = r; cx[i] = c - ((r - (r & 1)) >> 1); cz[i] = r; }
    int[][] D = [[1, 0], [1, -1], [0, -1], [-1, 0], [-1, 1], [0, 1]];
    ImmutableArray<ImmutableArray<int>>.Builder nbB = ImmutableArray.CreateBuilder<ImmutableArray<int>>(N);
    for (int i = 0; i < N; i++)
    {
        ImmutableArray<int>.Builder a = ImmutableArray.CreateBuilder<int>();
        foreach (int[] d in D) { int j = CubeIdx(W, H, cx[i] + d[0], cz[i] + d[1]); if (j >= 0) a.Add(j); }
        nbB.Add(a.ToImmutable());
    }
    ImmutableArray<ImmutableArray<int>> nb = nbB.MoveToImmutable();
    byte[] elev = new byte[N]; bool[] forest = new bool[N]; bool[] river = new bool[N]; bool[] road = new bool[N]; bool[] bridge = new bool[N];
    bool[] lake = new bool[N]; Feature[] feat = new Feature[N];
    HexMap grid = new HexMap(W, H, N, [.. cx], [.. cz], [.. col], [.. row], nb, [.. elev], [.. forest], [.. river], [.. lake], [.. bridge],
        [.. road], [.. feat], ImmutableHashSet<long>.Empty, [], [], [], []);
    int Hd(int a, int b) => Hdist(grid, a, b);

    // mulberry32, as in the testbed
    uint state = unchecked((uint)(seed * 7919 + 13));
    double Rng()
    {
        unchecked
        {
            state += 0x6D2B79F5;
            uint t = (state ^ (state >> 15)) * (1 | state);
            t = (t + ((t ^ (t >> 7)) * (61 | t))) ^ t;
            return (t ^ (t >> 14)) / 4294967296.0;
        }
    }
    Func<double, double, double> MakeNoise()
    {
        const int Q = 64;
        double[] g = new double[Q * Q];
        for (int i = 0; i < g.Length; i++) g[i] = Rng();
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
        for (int i = 0; i < o; i++) { s += a * n(x * f + i * 17.3, y * f + i * 9.1); t += a; a *= .5; f *= 2; }
        return s / t;
    }
    Func<double, double, double> n1 = MakeNoise();
    Func<double, double, double> n2 = MakeNoise();

    // 1. elevation by quantile
    double[] raw = new double[N]; double[] fr = new double[N];
    for (int i = 0; i < N; i++)
    {
        double x = col[i] + 0.5 * (row[i] & 1), y = row[i] * 0.866;
        raw[i] = Fbm(n1, x * P.ElevFreq, y * P.ElevFreq, 4);
        fr[i] = Fbm(n2, x * P.ForestFreq + 50, y * P.ForestFreq, 3);
    }
    double[] so = raw.Order().ToArray();
    double Q(double p) => so[Math.Min(N - 1, (int)Math.Floor(p * N))];
    double t1 = Q(P.PFlat), t2 = Q(P.PFlat + P.PH1), t3 = Q(P.PFlat + P.PH1 + P.PH2), t4 = Q(P.PFlat + P.PH1 + P.PH2 + P.PH3);
    for (int i = 0; i < N; i++) { double v = raw[i]; elev[i] = (byte)(v < t1 ? 0 : v < t2 ? 1 : v < t3 ? 2 : v < t4 ? 3 : 4); }

    // 2. entry roads: Blue (0) on the bottom edge, Red (1) on the top edge
    int nE = Math.Max(1, P.Entries);
    int[] PickCols()
    {
        int[] a = new int[nE];
        for (int k = 0; k < nE; k++)
        {
            double f = (k + 0.5) / nE + (Rng() - 0.5) * 0.5 / nE;
            a[k] = Math.Max(2, Math.Min(W - 3, (int)Math.Round(f * W)));
        }
        return a;
    }
    int[] top = PickCols();
    int[] bot = PickCols().Select(c => (H - 1) * W + c).ToArray();
    int[] bases = [.. top, .. bot];
    bool NearEntry(int i, int d) => bases.Any(e => Hd(e, i) < d);
    foreach (int b in bases)
        foreach (int t in InRadius(grid, b, 3 * S))
        {
            int d = Hd(b, t);
            elev[t] = (byte)Math.Min(elev[t], d <= S ? 0 : d <= 2 * S ? 1 : 2);
        }

    // 3. rivers flow downhill with momentum toward a random heading; trapped in a hollow they may pool into a lake
    bool OnEdge(int t) => row[t] == 0 || row[t] == H - 1 || col[t] == 0 || col[t] == W - 1;
    (double X, double Y) Pxy(int t) => (col[t] + 0.5 * (row[t] & 1), row[t] * 0.866);
    int[] MakeLake(int at)
    {
        int size = P.LakeMin + (int)Math.Floor(Rng() * (P.LakeMax - P.LakeMin + 1));
        ImmutableArray<int>.Builder lk = ImmutableArray.CreateBuilder<int>();
        lk.Add(at);
        bool[] inL = new bool[N];
        inL[at] = true; river[at] = true; lake[at] = true;
        ImmutableDictionary<int, double>.Builder front = ImmutableDictionary.CreateBuilder<int, double>();
        ImmutableArray<int>.Builder order = ImmutableArray.CreateBuilder<int>(); // insertion order, like the testbed's Map
        void Push(int t)
        {
            foreach (int n in nb[t])
                if (!inL[n] && !NearEntry(n, 5 * S) && !OnEdge(n))
                {
                    if (!front.ContainsKey(n)) order.Add(n);
                    front[n] = elev[n] + Rng() * 0.9;
                }
        }
        Push(at);
        while (lk.Count < size && front.Count > 0)
        {
            int best = -1; double bv = 1e9;
            foreach (int t in order) if (front[t] < bv) { bv = front[t]; best = t; }
            front.Remove(best);
            order.Remove(best);
            inL[best] = true; lk.Add(best); river[best] = true; lake[best] = true;
            Push(best);
        }
        return lk.ToArray();
    }
    void Flow(int start)
    {
        int cur = start;
        bool hasPrev = false;
        double pdx = 0, pdy = 0;
        double ang = Rng() * Math.PI * 2;
        double hx = Math.Cos(ang), hy = Math.Sin(ang);
        bool[] seen = new bool[N];
        seen[cur] = true; river[cur] = true;
        int lakes = 0;
        for (int st = 0; st < 500; st++)
        {
            if (OnEdge(cur)) break;
            (double cx0, double cy0) = Pxy(cur);
            int best = -1; double bs = 1e9; bool allUp = true;
            foreach (int n in nb[cur])
            {
                if (seen[n]) continue;
                (double nx2, double ny2) = Pxy(n);
                double dx = nx2 - cx0, dy = ny2 - cy0;
                if (elev[n] <= elev[cur]) allUp = false;
                double sc = elev[n] * 2.2 - 0.9 * (dx * hx + dy * hy) + Rng() * 1.3;
                if (hasPrev) sc -= 0.6 * (dx * pdx + dy * pdy);
                if (NearEntry(n, 5 * S)) sc += 60;
                if (sc < bs) { bs = sc; best = n; }
            }
            if (best < 0) break;
            if (allUp && lakes < 2 && Rng() < P.LakeChance)
            {
                int[] L = MakeLake(cur);
                lakes++;
                if (Rng() < 0.45) break;
                int outT = -1; double od = -1e9;
                foreach (int t in L) { (double x, double y) = Pxy(t); double dd = x * hx + y * hy; if (dd > od) { od = dd; outT = t; } }
                foreach (int t in L) seen[t] = true;
                cur = outT;
                continue;
            }
            if (river[best] && !seen[best]) break; // joined another river
            (double bx, double by) = Pxy(best);
            pdx = bx - cx0; pdy = by - cy0; hasPrev = true;
            seen[best] = true; river[best] = true; cur = best;
            if (lakes < 2 && st > 8 * S && elev[cur] == 0 && Rng() < 0.025) { int[] L = MakeLake(cur); lakes++; foreach (int t in L) seen[t] = true; }
        }
    }
    for (int k = 0; k < P.Rivers; k++)
    {
        int start = -1;
        for (int tries = 0; tries < 400; tries++)
        {
            int i = (int)Math.Floor(Rng() * N);
            if (river[i] || NearEntry(i, 7 * S) || OnEdge(i)) continue;
            if (nb[i].Any(n => river[n])) continue;
            start = i;
            if (elev[i] >= 2) break;
        }
        if (start >= 0) Flow(start);
    }
    for (int pass = 0; pass < 2; pass++)
        for (int i = 0; i < N; i++)
            if (river[i] && !lake[i] && nb[i].Count(n => lake[n]) >= 3) lake[i] = true;
    for (int i = 0; i < N; i++) if (river[i]) elev[i] = Math.Min(elev[i], (byte)1);

    // 4. forests by quantile
    double[] fs = fr.OrderDescending().ToArray();
    double ft = fs[(int)Math.Floor(P.ForestFrac * N)];
    for (int i = 0; i < N; i++) if (fr[i] > ft && !river[i] && !NearEntry(i, 3 * S)) forest[i] = true;

    // 5. points of interest
    ImmutableArray<int>.Builder pois = ImmutableArray.CreateBuilder<int>();
    void Add(int i, Feature type) { feat[i] = type; forest[i] = false; river[i] = false; pois.Add(i); }
    bool OkSite(int i, int minD) => !river[i] && feat[i] == Feature.None && elev[i] <= 2 && !NearEntry(i, 6 * S) && pois.All(p => Hd(p, i) >= minD);
    void Place(Feature type, int count, int minD, Func<int, bool> extra)
    {
        int placed = 0;
        for (int tries = 0; tries < 6000 && placed < count; tries++)
        {
            int i = (int)Math.Floor(Rng() * N);
            if (!OkSite(i, minD) || !extra(i)) continue;
            Add(i, type);
            placed++;
            if (type == Feature.City)
            {
                int ext = (int)Math.Floor(Rng() * 3);
                // as much ground as ever whatever the hex size: (1 + ext) old hexes are S² new ones each
                int more = (1 + ext) * S * S - 1;
                ImmutableArray<int>.Builder nbs = ImmutableArray.CreateBuilder<int>();
                void Front(int a) { foreach (int j in nb[a]) if (!river[j] && feat[j] == Feature.None && elev[j] <= 2 && !nbs.Contains(j)) nbs.Add(j); }
                Front(i);
                for (int k = 0; k < more && nbs.Count > 0; k++)
                {
                    int idx = (int)Math.Floor(Rng() * nbs.Count);
                    int j = nbs[idx];
                    nbs.RemoveAt(idx);
                    Add(j, Feature.City);
                    Front(j);
                }
            }
        }
    }
    Place(Feature.City, P.Cities, 6 * S, _ => true);
    Place(Feature.Factory, P.Factories, 2 * S, i => pois.Any(p => feat[p] == Feature.City && Hd(p, i) >= 2 * S && Hd(p, i) <= 3 * S) && !pois.Any(p => feat[p] == Feature.Factory && Hd(p, i) < 6 * S));
    Place(Feature.Oil, P.Oil, 4 * S, i => elev[i] <= 1 && !pois.Any(p => feat[p] == Feature.City && Hd(p, i) < 4 * S));
    foreach (int e in bases) { feat[e] = Feature.Entry; forest[e] = false; river[e] = false; }

    // 6. roads connect every entry and objective (A* preferring flat open ground and existing roads); river crossings become bridges
    float RCost(int a, int b)
    {
        if (road[b]) return 0.25f;
        float c = 1 + 2 * Math.Abs(elev[b] - elev[a]) + 0.3f * elev[b];
        if (forest[b]) c += 1.5f;
        if (river[b]) c += lake[b] ? 30 : 5;
        return c;
    }
    ImmutableArray<long>.Builder roadE = ImmutableArray.CreateBuilder<long>(); // insertion order matters for grading
    ImmutableHashSet<long>.Builder roadSet = ImmutableHashSet.CreateBuilder<long>();
    void AddE(int a, int b) { long k = (long)Math.Min(a, b) * N + Math.Max(a, b); if (roadSet.Add(k)) roadE.Add(k); }
    int e0 = top[0];
    road[e0] = true;
    ImmutableArray<int>.Builder conn = ImmutableArray.CreateBuilder<int>();
    conn.Add(e0);
    int[] targets = pois.Distinct().Concat(bases.Where(e => e != e0)).OrderBy(t => Hd(t, e0)).ToArray();
    foreach (int t in targets)
    {
        if (road[t]) continue;
        int near = conn[0];
        foreach (int c in conn) if (Hd(c, t) < Hd(near, t)) near = c;
        int[] path = AStar(grid, t, x => road[x], near, RCost, 0.25f, 80000);
        road[t] = true;
        conn.Add(t);
        if (path is not null)
        {
            int prev = t;
            foreach (int x in path) { road[x] = true; conn.Add(x); AddE(prev, x); prev = x; }
        }
    }
    for (int i = 0; i < N; i++) if (road[i]) { forest[i] = false; if (river[i]) bridge[i] = true; }

    // 7. grading: ramps so no road step exceeds one level, then tracks to any objective cut off by steep steps
    int Lv(int t) => river[t] && !bridge[t] ? -1 : elev[t];
    void Lower(int t) { if (elev[t] > 0) elev[t]--; }
    void GradeEdge(int a, int b)
    {
        int k = 0;
        while (Math.Abs(Lv(a) - Lv(b)) > 1 && k++ < 6)
        {
            if (Lv(a) > Lv(b)) Lower(a); else Lower(b);
            if (Lv(a) == -1 || Lv(b) == -1) { int hi = Lv(a) > Lv(b) ? a : b; if (elev[hi] > 0) elev[hi] = 0; }
        }
    }
    for (int pass = 0; pass < 8; pass++)
    {
        int bad = 0;
        foreach (long k in roadE) { int a = (int)(k / N), b = (int)(k % N); if (Math.Abs(Lv(a) - Lv(b)) > 1) { GradeEdge(a, b); bad++; } }
        if (bad == 0) break;
    }
    bool[] ReachFrom(int[] starts)
    {
        bool[] seen = new bool[N];
        ImmutableArray<int>.Builder q = ImmutableArray.CreateBuilder<int>();
        foreach (int s0 in starts) { seen[s0] = true; q.Add(s0); }
        for (int i = 0; i < q.Count; i++)
        {
            int t = q[i];
            foreach (int n in nb[t]) if (!seen[n] && !(river[n] && !bridge[n]) && Math.Abs(Lv(n) - Lv(t)) <= 1) { seen[n] = true; q.Add(n); }
        }
        return seen;
    }
    for (int it = 0; it < 6; it++)
    {
        bool[] seen = ReachFrom(bases);
        int[] cut = pois.Distinct().Concat(bases).Where(t => !seen[t]).ToArray();
        if (cut.Length == 0) break;
        foreach (int t in cut)
        {
            int[] path = AStar(grid, t, x => seen[x], bases[0], (a, b) => river[b] && !bridge[b] ? float.PositiveInfinity : 1 + Math.Abs(Lv(a) - Lv(b)), 1, 40000);
            if (path is null) continue;
            int prev = t;
            foreach (int x in path) { GradeEdge(prev, x); prev = x; }
        }
    }
    ImmutableArray<int> poiList = pois.Distinct().Where(p => feat[p] != Feature.None && feat[p] != Feature.Entry).ToImmutableArray();

    // 8. objectives: city clusters, factories, oil fields, bridge clusters, junctions (≥ 3 road links), entry roads
    ImmutableArray<Objective>.Builder objs = ImmutableArray.CreateBuilder<Objective>();
    bool[] taken = new bool[N];
    void PushObj(ObjKind kind, int[] tiles, int home)
    {
        int c = tiles[0], bsum = int.MaxValue;
        foreach (int t in tiles) { int d = tiles.Sum(u => Hd(t, u)); if (d < bsum) { bsum = d; c = t; } }
        objs.Add(new Objective(objs.Count, kind, [.. tiles], c, home));
    }
    int[] Grow(int p, Func<int, bool> pred)
    {
        ImmutableArray<int>.Builder cl = ImmutableArray.CreateBuilder<int>();
        cl.Add(p); taken[p] = true;
        for (int i = 0; i < cl.Count; i++) foreach (int n in nb[cl[i]]) if (!taken[n] && pred(n)) { taken[n] = true; cl.Add(n); }
        return cl.ToArray();
    }
    ImmutableHashSet<long> roadEdges = roadSet.ToImmutable();
    bool HasRoad(int a, int b) => roadEdges.Contains((long)Math.Min(a, b) * N + Math.Max(a, b));
    foreach (int p in poiList)
    {
        if (taken[p]) continue;
        if (feat[p] == Feature.City) PushObj(ObjKind.City, Grow(p, n => feat[n] == Feature.City), -1);
        else if (feat[p] == Feature.Factory) { taken[p] = true; PushObj(ObjKind.Factory, [p], -1); }
        else if (feat[p] == Feature.Oil) { taken[p] = true; PushObj(ObjKind.Oil, [p], -1); }
    }
    for (int i = 0; i < N; i++) if (bridge[i] && !taken[i]) PushObj(ObjKind.Bridge, Grow(i, n => bridge[n]), -1);
    for (int i = 0; i < N; i++)
        if (road[i] && feat[i] == Feature.None && !bridge[i] && nb[i].Count(n => HasRoad(i, n)) >= 3 &&
            !objs.Any(o => Hd(o.Center, i) < 3 * S) && bases.All(e => Hd(i, e) > 3 * S))
            PushObj(ObjKind.Junction, [i], -1);
    foreach (int e in bot) PushObj(ObjKind.Entry, [e], 0);
    foreach (int e in top) PushObj(ObjKind.Entry, [e], 1);
    int[] objAt = Enumerable.Repeat(-1, N).ToArray();
    foreach (Objective o in objs) foreach (int t in o.Tiles) objAt[t] = o.Id;

    return new HexMap(W, H, N, [.. cx], [.. cz], [.. col], [.. row], nb, [.. elev], [.. forest], [.. river], [.. lake], [.. bridge],
        [.. road], [.. feat], roadEdges, [[.. bot], [.. top]], poiList, objs.ToImmutable(), [.. objAt], P.LevelMeters, P.HillMeters, seed);
}
