// The assault point where side f is most overwhelmingly superior, for assaulters at hex from (lead: their lead squad, -1 for
// new ones), and by how much (Odds). Assault points on towns, factories and oil fields the side does not hold, that no
// other battalion of its assaulters has. Ours: these assaulters, and every squad that can hit the place from where it
// stands or is going (batteries posted against it, anything within its range), by strength. Theirs: what the side knows of
// within 10 hexes of it; a place nobody is known at counts as held by an infantry battalion (buildings hide men
// until you are close) unless the side has a squad within 4 hexes. Even
// odds: the nearest.
(StratNode Point, float Odds) PickAssault(World w, StrategyMap s, int f, int from, int lead)
{
    HexMap m = w.M;
    ImmutableHashSet<int> taken = w.U.Where(u => u.Alive && u.Side == f && u.Assaulter && u.Lead != lead).Select(u => u.P.Post).ToImmutableHashSet();
    UnitState[] ours = w.U.Where(u => u.Alive && u.Side == f && u.Type != UnitType.Log && !IsPlayerT(u.Type)).ToArray();
    float own = lead < 0 ? Tc(w, UnitType.Inf).Squads * w.C.PowInf : ours.Where(u => u.Lead == lead).Sum(u => Pow(w, u.Type) * u.Strength / 100);
    System.Collections.Generic.Dictionary<int, float> odds = new System.Collections.Generic.Dictionary<int, float>(); // by target
    float OddsAt(int target)
    {
        if (odds.TryGetValue(target, out float known)) return known;
        StratNode t = s.Nodes[target];
        float us = own, them = 0;
        foreach (UnitState u in ours)
        {
            if (lead >= 0 && u.Lead == lead) continue;
            int at = u.P.Dest >= 0 ? u.P.Dest : u.Tile;
            bool hits = u.P.Aim == t.Tile || (u.Assaulter && u.P.Post >= 0 && s.Nodes[u.P.Post].Target == target) || Hdist(m, at, t.Tile) <= RangeOf(w, u.Type, at, t.Tile) + 2;
            if (hits) us += Pow(w, u.Type) * u.Strength / 100;
        }
        foreach (Contact c in w.F[f].Contacts.Values)
            if (c.Type != UnitType.Log && Hdist(m, c.Tile, t.Tile) <= 10) them += Pow(w, c.Type) * c.Strength / 100;
        if (them == 0 && !ours.Any(u => Hdist(m, u.Tile, t.Tile) <= 4)) them = Tc(w, UnitType.Inf).Squads * w.C.PowInf;
        return odds[target] = us / Math.Max(0.5f, them);
    }
    StratNode best = null;
    float bo = 0;
    int bd = int.MaxValue;
    foreach (StratNode p in s.Nodes)
    {
        if (p.Kind != "assault" || taken.Contains(p.Id)) continue;
        StratNode t = s.Nodes[p.Target];
        if (t.Kind is not ("town" or "factory" or "oil") || t.Owner == f) continue;
        float o = OddsAt(p.Target);
        int d = Hdist(m, from, p.Tile);
        if (best is null || o > bo + 0.01f || (o > bo - 0.01f && d < bd)) (best, bo, bd) = (p, o, d);
    }
    return (best, bo);
}
