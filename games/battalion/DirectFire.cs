// Direct fire at the best visible enemy in range, from exact positions (halfway between hexes counts half a hex): every
// body of the platoon fires a burst at it (LaunchRounds). Of the enemies its side sees there, only one that its men have a clear shot at
// (canHit: not behind a wall, trees or a rise) will do; with none it looks again in a second.
void DirectFire(World w, ref UnitState u, Func<UnitState, UnitState, bool> canHit)
{
    TypeCfg t = Tc(w, u.Type);
    if (u.Cool > 0 || u.Supply < t.AmmoCost) return;
    System.Collections.Generic.List<(float Score, int Ix)> inReach = new System.Collections.Generic.List<(float Score, int Ix)>();
    for (int j = 0; j < w.U.Length; j++)
    {
        UnitState e = w.U[j];
        if (!e.Alive || e.Side == u.Side) continue;
        float d = UDist(w, u, e);
        if (d < 0.5f || d > RangeOf(w, u.Type, u.Tile, e.Tile) + 1e-6f) continue;
        if (!CanSpot(w, u, e)) continue;
        // its plan's target first; and rather the one it is firing at than one as good
        inReach.Add((FireScore3(w, u, e, d) - (e.Id == u.P.Target ? 1000 : 0) - (e.Id == u.AimUnit ? 2 : 0), j));
    }
    int best = -1;
    foreach ((float _, int j) in inReach.OrderBy(x => x.Score).ThenBy(x => x.Ix).Take(8))
        if (canHit(u, w.U[j])) { best = j; break; }
    if (best < 0)
    {
        if (inReach.Count > 0) u.Cool = w.C.Pace;
        return;
    }
    ref UnitState target = ref w.U[best];
    bool assault = u.Type == UnitType.Inf && u.P.Kind == "assault" && UDist(w, u, target) <= 1;
    w.Fx.Add(new FxRec(w.T, "shot", u.Id, target.Id, target.Tile, u.Side, assault, false, false)); // rounds: the damage lands when they hit (LandImpacts)
    u.Cool = t.FireCooldown * (1 + u.Supp);
    u.Supply -= t.AmmoCost;
    u.LastFired = w.T;
    u.Revealed = true;
    u.AimUnit = target.Id;
    AmmoUsed(w, ref u);
}
