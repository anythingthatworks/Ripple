// Whether a squad on the march stops for its battalion: one over 2 hexes ahead of its lead squad, for the lead; a lead squad
// with one on the move over 5 hexes behind it, for that one.
bool WaitForSquads(World w, UnitState u)
{
    if (u.Lead < 0 || u.P.Dest < 0) return false;
    int Left(UnitState v) => Hdist(w.M, v.Tile, u.P.Dest);
    if (u.Lead != u.Id)
    {
        if (!HasUnit(w, u.Lead)) return false;
        UnitState l = Un(w, u.Lead);
        return l.P.Dest >= 0 && l.Tile != l.P.Dest && Hdist(w.M, u.Tile, l.Tile) > 2 && Left(u) + 2 < Left(l);
    }
    foreach (UnitState v in w.U)
        if (v.Alive && v.Lead == u.Id && v.Id != u.Id && v.Type != UnitType.Log && v.Moving && Hdist(w.M, u.Tile, v.Tile) > 5 && Left(v) > Left(u) + 4) return true;
    return false;
}
