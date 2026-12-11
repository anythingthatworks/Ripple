// The task point for a unit's goal: infantry stands ON a hex it must capture or hold; artillery stands off behind the
// objective (Range − 6 back toward its base); others spread around the objective. No goal: wait near an entry road.
int ObjectiveFor(World w, ref UnitState u)
{
    u.MustOccupy = false;
    HexMap m = w.M;
    UnitState me = u;
    if (u.GoalId < 0)
    {
        int[] c0 = InRadius(m, NearestEntry(w, u.Side, u.Tile), 3).Where(x => Passable(w, me.Type, x)).ToArray();
        return c0.Length > 0 ? c0[(int)((long)u.Id * 7919 % c0.Length)] : u.Tile;
    }
    Objective o = m.Objs[u.GoalId];
    int anchor = o.Center;
    if (u.Type == UnitType.Art)
    {
        int[] line = HexLine(m, o.Center, w.F[u.Side].Base).Where(x => x >= 0).ToArray();
        anchor = line[Math.Min(Math.Max(1, (int)Tc(w, UnitType.Art).Range - 6), line.Length - 1)];
        if (!Passable(w, UnitType.Art, anchor)) anchor = NearestWhere(w, anchor, 12, x => Passable(w, UnitType.Art, x));
        if (AbandonedNear(w, u, anchor)) return NearestWhere(w, anchor, Tc(w, UnitType.Art).AbandonRadius + 6, x => Passable(w, UnitType.Art, x) && !AbandonedNear(w, me, x));
    }
    if (u.Type == UnitType.Inf && o.Kind != ObjKind.Junction)
    {
        bool assault = u.GoalMode == "CAPTURE";
        bool Want(int x) => assault ? o.Kind == ObjKind.Bridge || w.Owner[x] != me.Side : w.Owner[x] == me.Side;
        if (o.Tiles.Contains(u.Tile) && Want(u.Tile) && !ParkedFriendInf(w, u, u.Tile)) { u.MustOccupy = true; return u.Tile; }
        foreach (int x in o.Tiles)
        {
            if (!Want(x) || ParkedFriendInf(w, u, x)) continue;
            int oc = w.Occ[x];
            if (oc == 0 || oc == u.Id || Un(w, oc).Side != u.Side || Un(w, oc).Type != UnitType.Inf) { u.MustOccupy = true; return x; }
        }
    }
    int[] cands = InRadius(m, anchor, w.C.Spread).Where(x => Passable(w, me.Type, x) && !VehicleBarred(w, me, x)).ToArray();
    return cands.Length == 0 ? anchor : cands[(int)((long)u.Id * 7919 % cands.Length)];
}
