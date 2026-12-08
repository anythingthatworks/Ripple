// Whether a known enemy can hit hex h from where it was last seen.
bool CanThreat(World w, Contact e, int h)
{
    int d = Hdist(w.M, e.Tile, h);
    if (e.Type == UnitType.Art) return d >= Tc(w, UnitType.Art).MinRange && d <= Tc(w, UnitType.Art).Range;
    if (e.Type == UnitType.Log) return false;
    return d <= RangeOf(w, e.Type, e.Tile, h);
}
