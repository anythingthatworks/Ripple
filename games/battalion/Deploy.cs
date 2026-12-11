// The battle opens on an established front: each side's starting battalions already in place behind the line halfway
// between the two sides' entry roads (FrontOf 0), spread across the map in lanes. Infantry dug in a few hundred metres back (all hold a while before moving), tanks
// behind them, guns further back but in range of the enemy line; trucks a little behind their battalions.
void Deploy(World w, int f)
{
    HexMap m = w.M;
    (UnitType Type, int Lane, int Lanes, int Lo, int Hi)[] order =
    [
        (UnitType.Inf, 0, 4, -24, -16), (UnitType.Inf, 1, 4, -24, -16), (UnitType.Inf, 2, 4, -24, -16), (UnitType.Inf, 3, 4, -24, -16),
        (UnitType.Tank, 0, 2, -44, -32), (UnitType.Tank, 1, 2, -44, -32),
        (UnitType.Art, 0, 2, -56, -44), (UnitType.Art, 1, 2, -56, -44),
    ];
    foreach ((UnitType type, int lane, int lanes, int lo, int hi) in order)
    {
        float col = (lane + 0.5f) / lanes * m.W;
        float mid = (lo + hi) / 2f;
        int best = -1;
        float bs = float.MaxValue;
        for (int t = 0; t < m.N; t++)
        {
            int adv = f == 0 ? FrontOf(m, t) : -FrontOf(m, t);
            if (adv < lo || adv > hi || w.Occ[t] != 0 || m.Feat[t] != Feature.None || !SquadOk(w, type, f, t)) continue;
            float s = Math.Abs(m.Col[t] + 0.5f * (m.Row[t] & 1) - col) + Math.Abs(adv - mid) * 0.5f;
            if (s < bs) { bs = s; best = t; }
        }
        if (best < 0) continue;
        int[] back = HexLine(m, best, w.F[f].Base).Where(x => x >= 0).ToArray();
        int truck = back[Math.Min(8, back.Length - 1)];
        truck = NearestWhere(w, truck, 6, x => w.Occ[x] == 0 && Passable(w, UnitType.Log, x));
        AddBattalion(w, type, f, best, truck, true);
        LogEvent(w, $"{SideName(f)} {type} battalion holds the line at {Tn(w, best)}");
    }
}
