// The ONE position score: cover·cover + vision·newVision/10 + reach·(enemy power in my fire) + support·min(3, support)
// − threat·threat − goal·distance to the goal + stay·[current hex]   (weights per unit type).
float HexScore(World w, UnitState u, Ctx k, int h, int goal, bool[] ownVis)
{
    HexWeights W = w.C.Weights[(int)u.Type];
    float reach = 0;
    foreach (Contact e in k.CombatKnown)
    {
        if (!e.Seen) continue;
        int d = Hdist(w.M, h, e.Tile);
        bool hit = u.Type == UnitType.Art ? ArtCanHit(w, h, e.Tile) : d >= 1 && d <= RangeOf(w, u.Type, h, e.Tile) && SeeLine(w, h, e.Tile);
        if (hit) reach += Pow(w, e.Type) * e.Strength / 100;
    }
    float cover = Rnd2(CoverOf(w, h, false) + (Wet(w, h) ? -1 : 0));
    float vision = W.Vision == 0 ? 0 : Rnd2(NewVision(w, u, h, ownVis) / 10f);
    float support = W.Support == 0 ? 0 : Rnd2(Math.Min(3, SupportAt(w, u, h)));
    float threat = Rnd2(w.F[u.Side].Th[h]);
    int g = goal >= 0 ? Hdist(w.M, h, goal) : 0;
    int stay = h == u.Tile ? 1 : 0;
    return Rnd2(W.Cover * cover + W.Vision * vision + W.Reach * Rnd2(reach) + W.Support * support - W.Threat * threat - W.Goal * g + W.Stay * stay);
}
