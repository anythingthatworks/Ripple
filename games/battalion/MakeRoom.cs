// Friendly units pass through each other, but two do not park on one hex: the later arrival steps to the best free neighbour.
void MakeRoom(World w, ref UnitState u, float dt)
{
    if (u.Type == UnitType.Log || IsPlayerT(u.Type)) return;
    int oid = ParkedFriend(w, u, u.Tile);
    if (oid == 0) return;
    UnitState o = Un(w, oid);
    bool Holds(UnitState x) => x.Type == UnitType.Inf && x.MustOccupy && x.Tile == x.Objective;
    if (Holds(u)) return;
    bool vehicleOnObjective = u.Type != UnitType.Inf && VehicleBarred(w, u, u.Tile);
    if (!Holds(o) && !vehicleOnObjective && (o.StillT < u.StillT || (o.StillT == u.StillT && o.Id > u.Id))) return;
    int d = u.P.Dest;
    int best = -1; float bs = float.MaxValue;
    foreach (int n in w.M.Nb[u.Tile])
    {
        float mc = MoveCost(w, u.Type, u.Tile, n);
        if (!Passable(w, u.Type, n) || StepBlocked(w, u, n) || ParkedFriend(w, u, n) != 0 || (Wet(w, n) && !Wet(w, u.Tile)) || float.IsPositiveInfinity(mc)) continue;
        float s = (d >= 0 ? Hdist(w.M, n, d) * 2 : 0) + w.F[u.Side].Th[n] * 3 + mc;
        if (s < bs) { bs = s; best = n; }
    }
    if (best < 0) return;
    u.NextTile = best;
    u.Sidestep = true;
    Advance(w, ref u, dt);
}
