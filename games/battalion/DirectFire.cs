// Direct fire at the best visible enemy in range, from exact positions (halfway between hexes counts half a hex): every
// body of the platoon fires a round at it (LaunchRounds).
void DirectFire(World w, ref UnitState u)
{
    TypeCfg t = Tc(w, u.Type);
    if (u.Cool > 0 || u.Supply < t.AmmoCost) return;
    int best = -1;
    float bs = float.MaxValue;
    for (int j = 0; j < w.U.Length; j++)
    {
        UnitState e = w.U[j];
        if (!e.Alive || e.Side == u.Side) continue;
        float d = UDist(w, u, e);
        if (d < 0.5f || d > RangeOf(w, u.Type, u.Tile, e.Tile) + 1e-6f) continue;
        if (!CanSpot(w, u, e)) continue;
        float s = FireScore3(w, u, e, d) - (e.Id == u.P.Target ? 1000 : 0); // its plan's target first
        if (s < bs) { bs = s; best = j; }
    }
    if (best < 0) return;
    ref UnitState target = ref w.U[best];
    bool assault = u.Type == UnitType.Inf && u.P.Kind == "assault" && UDist(w, u, target) <= 1;
    w.Fx.Add(new FxRec(w.T, "shot", u.Id, target.Id, target.Tile, u.Side, assault, false, false)); // rounds: the damage lands when they hit (LandImpacts)
    u.Cool = t.FireCooldown * (1 + u.Supp);
    float before = u.Supply;
    u.Supply -= t.AmmoCost;
    u.LastFired = w.T;
    u.Revealed = true;
    AmmoUsed(w, ref u, before);
}
