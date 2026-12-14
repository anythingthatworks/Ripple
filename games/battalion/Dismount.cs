// A platoon gets off its trucks at hex at: each squad to a free hex by them (the lead nearest), and nobody rides again before until.
void Dismount(World w, int[] squads, int at, float until)
{
    foreach (int j in squads.OrderBy(j => w.U[j].Slot))
    {
        ref UnitState u = ref w.U[j];
        u.WalkUntil = until;
        if (u.Ride < 0) continue;
        int side = u.Side;
        int hex = NearestWhere(w, at, 4, x => w.Occ[x] == 0 && SquadOk(w, UnitType.Inf, side, x) && !Wet(w, x));
        w.Occ[hex] = u.Id;
        (u.Ride, u.Tile, u.NextTile, u.Prog, u.Moving, u.StillT, u.HasPath, u.PathDest, u.PathFail) = (-1, hex, -1, 0, false, 0, false, -1, false);
        u.Path = ImmutableArray<int>.Empty;
        u.Vis = ImmutableArray<int>.Empty;
    }
}
