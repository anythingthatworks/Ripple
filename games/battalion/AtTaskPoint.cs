bool AtTaskPoint(World w, UnitState u)
{
    if (u.Objective < 0 || VehicleBarred(w, u, u.Tile)) return false;
    if (u.MustOccupy) return u.Tile == u.Objective;
    return Hdist(w.M, u.Tile, u.Objective) <= 1;
}
