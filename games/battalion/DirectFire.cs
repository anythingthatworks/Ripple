// Direct fire at the best visible enemy in range, from exact positions (halfway between hexes counts half a hex).
void DirectFire(World w, ref UnitState u)
{
    var t = Tc(w, u.Type);
    if (u.Cool > 0 || u.Supply < t.AmmoCost) return;
    var best = -1;
    var bs = float.MaxValue;
    for (var j = 0; j < w.U.Length; j++)
    {
        var e = w.U[j];
        if (!e.Alive || e.Side == u.Side) continue;
        var d = UDist(w, u, e);
        if (d < 0.5f || d > RangeOf(w, u.Type, u.Tile, e.Tile) + 1e-6f) continue;
        if (!CanSpot(w, u, e)) continue;
        var s = FireScore3(w, u, e, d);
        if (s < bs) { bs = s; best = j; }
    }
    if (best < 0) return;
    ref var target = ref w.U[best];
    var assault = u.Type == UnitType.Inf && u.P.Kind == "assault" && UDist(w, u, target) <= 1;
    w.Fx.Add(new FxRec(w.T, "shot", u.Id, target.Id, target.Tile, u.Side));
    AddScar(w, target.Tile, w.C.ScarHit);
    Degrade(w, target.Tile, w.C.HitVeg);
    ApplyHit(w, ref u, ref target, ComputeDamage(w, u, target, assault, false, false) * DamageScale(target.Type));
    u.Cool = t.FireCooldown * (1 + u.Supp);
    u.Supply -= t.AmmoCost;
    u.LastFired = w.T;
    u.Revealed = true;
}
