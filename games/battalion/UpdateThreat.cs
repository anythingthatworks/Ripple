// One map per side: the likelihood (0..1) of being killed at each hex.
//   raw = Σ known enemy reach (weapon range incl. height and sight; an approach band beyond it; artillery coverage)
//         × freshness × strength ÷ (1 + cover), plus an unseen-enemy prior near enemy-held ground
//   raw ÷= 1 + FriendW × friendly power nearby; roads × RoadFriendly in friendly territory, × RoadEnemy in enemy territory
//   threat = 1 − exp(−raw / ThScale). The logistics map leaves players out (trucks cannot see them).
void UpdateThreat(World w, int side)
{
    Config c = w.C;
    HexMap m = w.M;
    FacW f = w.F[side];
    int n = m.N;
    float[] raw = new float[n]; float[] fr = new float[n]; float[] en = new float[n]; float[] rr = new float[n]; float[] er = new float[n];
    foreach (Contact k in f.Contacts.Values)
    {
        if (k.Type == UnitType.Log) continue;
        float age = Ago(w, k.T);
        if (age > c.DangerMemory) continue;
        float wgt = Pow(w, k.Type) * k.Strength / 100 * (1 - age / (c.DangerMemory + 1)) * (k.Heard ? c.ThHeardW : 1);
        bool player = k.Type == UnitType.Player;
        if (k.Type == UnitType.Art)
        {
            TypeCfg art = Tc(w, UnitType.Art);
            foreach (int t in InRadius(m, k.Tile, (int)art.Range))
            {
                if (Hdist(m, k.Tile, t) < art.MinRange) continue;
                raw[t] += wgt * c.ThArtW / (1 + Math.Max(-0.5f, CoverOf(w, t, true)));
            }
        }
        else
        {
            float range = Tc(w, k.Type).Range;
            int r = (int)range + c.HeightRangeBonus + c.ThApproach;
            bool[] seen = new bool[k.Heard ? 0 : n]; // the hexes it sees, found all at once
            if (!k.Heard) foreach (int t in VisibleFrom(w, k.Tile, Math.Min(c.Vision, (int)range + c.HeightRangeBonus))) seen[t] = true;
            foreach (int t in InRadius(m, k.Tile, r))
            {
                int d = Hdist(m, k.Tile, t);
                float reach;
                if (d <= RangeOf(w, k.Type, k.Tile, t) && (k.Heard || seen[t])) reach = 1;
                else if (d > range) reach = c.ThApproachW * Math.Max(0, 1 - (d - range) / (c.ThApproach + 1));
                else reach = c.ThApproachW;
                if (reach <= 0) continue;
                float v = wgt * reach / (1 + Math.Max(-0.5f, CoverOf(w, t, false)));
                raw[t] += v;
                if (player) rr[t] += v;
            }
        }
        foreach (int t in InRadius(m, k.Tile, c.ThFriendRadius))
        {
            float v = wgt * (1 - Hdist(m, t, k.Tile) / (float)(c.ThFriendRadius + 1));
            en[t] += v;
            if (player) er[t] += v;
        }
    }
    // unseen-enemy prior: BFS distance to the nearest enemy-held hex
    int[] dist = Enumerable.Repeat(-1, n).ToArray();
    ImmutableArray<int>.Builder q = ImmutableArray.CreateBuilder<int>();
    for (int t = 0; t < n; t++) if (w.Owner[t] == 1 - side) { dist[t] = 0; q.Add(t); }
    for (int i = 0; i < q.Count; i++)
    {
        int t = q[i];
        if (dist[t] >= c.ThPriorScale) continue;
        foreach (int nb in m.Nb[t]) if (dist[nb] < 0) { dist[nb] = dist[t] + 1; q.Add(nb); }
    }
    float Prior(int t) => dist[t] >= 0 ? c.ThPrior * Math.Max(0, 1 - dist[t] / (float)c.ThPriorScale) : 0;
    for (int t = 0; t < n; t++) raw[t] += Prior(t);
    foreach (UnitState u in w.U)
    {
        if (!u.Alive || u.Side != side || u.Type == UnitType.Log) continue;
        float p = Pow(w, u.Type) * u.Strength / 100;
        foreach (int t in InRadius(m, u.Tile, c.ThFriendRadius)) fr[t] += p * (1 - Hdist(m, t, u.Tile) / (float)(c.ThFriendRadius + 1));
    }
    for (int t = 0; t < n; t++)
    {
        float r = raw[t] / (1 + c.ThFriendW * fr[t]);
        if (m.Road[t]) r *= fr[t] >= en[t] + Prior(t) ? c.ThRoadFriendly : c.ThRoadEnemy;
        f.Th[t] = 1 - MathF.Exp(-r / c.ThScale);
        float rl = (raw[t] - rr[t]) / (1 + c.ThFriendW * fr[t]);
        if (m.Road[t]) rl *= fr[t] >= en[t] - er[t] + Prior(t) ? c.ThRoadFriendly : c.ThRoadEnemy;
        f.ThLog[t] = 1 - MathF.Exp(-rl / c.ThScale);
    }
    f.Fr = fr;
    f.En = en;
}
