// How far side f is superior at strategy point target, for an assault by own power (the platoon lead's own squads are not counted again). Ours: own, and every squad
// that can hit the place from where it is going (now: from where it is, and assaulters only once they are near it): batteries posted against it, anything within its range, and other assaulters after
// it, by strength. Theirs: what the side knows of within 10 hexes of it, infantry counting DefenderWorth each, as walls and holes make up for men; a
// place nobody is known at counts as held by a platoon (buildings hide men until you are close) unless the side has a squad within 4 hexes. Halved
// for a while after an assault there broke.
float AssaultOdds(World w, StrategyMap s, int f, int target, int lead, float own, bool now)
{
    HexMap m = w.M;
    StratNode t = s.Nodes[target];
    float us = own, them = 0;
    bool near = false;
    foreach (UnitState u in w.U)
    {
        if (!u.Alive || u.Side != f || u.Type == UnitType.Log || IsPlayerT(u.Type)) continue;
        if (Hdist(m, u.Tile, t.Tile) <= 4) near = true;
        if ((lead >= 0 && u.Lead == lead) || u.P.Node == "withdraw") continue;
        int at = now || u.P.Dest < 0 ? u.Tile : u.P.Dest;
        bool with = u.Assaulter && u.P.Post >= 0 && s.Nodes[u.P.Post].Target == target;
        bool hits = with ? !now || Hdist(m, at, t.Tile) <= 20
            : u.P.Aim == t.Tile ? !now || Hdist(m, u.Tile, u.P.Dest) <= 1
            : Hdist(m, at, t.Tile) <= RangeOf(w, u.Type, at, t.Tile) + 2 && u.Type != UnitType.Art;
        if (hits) us += Pow(w, u.Type) * u.Strength / 100;
    }
    foreach (Contact c in w.F[f].Contacts.Values)
        if (c.Type != UnitType.Log && Hdist(m, c.Tile, t.Tile) <= 10) them += Pow(w, c.Type) * c.Strength / 100 * (c.Type == UnitType.Inf ? w.C.DefenderWorth : 1);
    if (them == 0 && !near) them = Tc(w, UnitType.Inf).Squads * w.C.PowInf * w.C.DefenderWorth;
    float odds = us / Math.Max(0.5f, them);
    return w.F[f].S.Beaten.TryGetValue(target, out float when) && Ago(w, when) < 300 ? odds / 2 : odds;
}
