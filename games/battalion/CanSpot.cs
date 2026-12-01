bool CanSpot(World w, UnitState u, UnitState e)
{
    var d = Hdist(w.M, u.Tile, e.Tile);
    if (d > w.C.Vision) return false;
    if (!SeeLine(w, u.Tile, e.Tile)) return false;
    if (ConcealingHex(w, e.Tile) && !e.Revealed && d > w.C.ConcealSpotRange) return false;
    return true;
}
