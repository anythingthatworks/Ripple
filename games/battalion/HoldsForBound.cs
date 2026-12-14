// Whether a squad storming a place stays where it is for now. Pinned men do not get up. With the enemy about, the squads go in bounds: half of them rush while the
// other half fires, in turns of BoundSeconds; the last RushHexes everybody goes at once.
bool HoldsForBound(World w, UnitState u)
{
    if (u.P.Node != "storm" || u.P.Dest < 0) return false;
    if (u.Supp > 0.65f) return true;
    if (Hdist(w.M, u.Tile, u.P.Dest) <= w.C.RushHexes) return false;
    if (!w.F[u.Side].Contacts.Values.Any(k => k.Seen && k.Type != UnitType.Log && Hdist(w.M, k.Tile, u.Tile) <= 14)) return false;
    if (!w.U.Any(v => v.Alive && v.Lead == u.Lead && v.Id != u.Id && v.Type == UnitType.Inf && (v.Slot & 1) != (u.Slot & 1))) return false;
    return (((int)(w.T / w.C.BoundSeconds) + u.Slot) & 1) == 0;
}
