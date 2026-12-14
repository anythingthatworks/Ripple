// The assault point where side f is most superior (AssaultOdds), for assaulters at hex from (lead: their lead squad, -1 for
// new ones), and by how much. Assault points on towns, factories and oil fields the side does not hold, that no
// other platoon of its assaulters has. Even odds: the nearest.
(StratNode Point, float Odds) PickAssault(World w, StrategyMap s, int f, int from, int lead)
{
    HexMap m = w.M;
    ImmutableHashSet<int> taken = w.U.Where(u => u.Alive && u.Side == f && u.Assaulter && u.Lead != lead).Select(u => u.P.Post).ToImmutableHashSet();
    float own = lead < 0 ? Tc(w, UnitType.Inf).Squads * w.C.PowInf : w.U.Where(u => u.Alive && u.Lead == lead && u.Type != UnitType.Log).Sum(u => Pow(w, u.Type) * u.Strength / 100);
    System.Collections.Generic.Dictionary<int, float> odds = new System.Collections.Generic.Dictionary<int, float>(); // by target
    StratNode best = null;
    float bo = 0;
    int bd = int.MaxValue;
    foreach (StratNode p in s.Nodes)
    {
        if (p.Kind != "assault" || taken.Contains(p.Id)) continue;
        StratNode t = s.Nodes[p.Target];
        if (t.Kind is not ("town" or "factory" or "oil") || t.Owner == f) continue;
        if (!odds.TryGetValue(p.Target, out float o)) odds[p.Target] = o = AssaultOdds(w, s, f, p.Target, lead, own, false);
        int d = Hdist(m, from, p.Tile);
        if (best is null || o > bo + 0.01f || (o > bo - 0.01f && d < bd)) (best, bo, bd) = (p, o, d);
    }
    return (best, bo);
}
