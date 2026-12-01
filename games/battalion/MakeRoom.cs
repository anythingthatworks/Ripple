// Friendly units pass through each other, but two do not park on one hex: the later arrival steps to the best free neighbour.
void MakeRoom(World w, ref UnitState u, float dt)
{
    if (u.Type == UnitType.Log || IsPlayerT(u.Type)) return;
    var oid = ParkedFriend(w, u, u.Tile);
    if (oid == 0) return;
    var o = Un(w, oid);
    bool Holds(UnitState x) => x.Type == UnitType.Inf && x.MustOccupy && x.Tile == x.Objective;
    if (Holds(u)) return;
    var vehicleOnObjective = u.Type != UnitType.Inf && VehicleBarred(w, u, u.Tile);
    if (!Holds(o) && !vehicleOnObjective && (o.StillT < u.StillT || (o.StillT == u.StillT && o.Id > u.Id))) return;
    var d = u.P.Dest;
    int best = -1; var bs = float.MaxValue;
    foreach (var n in w.M.Nb[u.Tile])
    {
        var mc = MoveCost(w, u.Type, u.Tile, n);
        if (!Passable(w, u.Type, n) || StepBlocked(w, u, n) || ParkedFriend(w, u, n) != 0 || (Wet(w, n) && !Wet(w, u.Tile)) || float.IsPositiveInfinity(mc)) continue;
        var s = (d >= 0 ? Hdist(w.M, n, d) * 2 : 0) + w.F[u.Side].Th[n] * 3 + mc;
        if (s < bs) { bs = s; best = n; }
    }
    if (best < 0) return;
    u.NextTile = best;
    u.Sidestep = true;
    Advance(w, ref u, dt);
}
