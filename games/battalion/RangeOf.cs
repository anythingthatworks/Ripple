float RangeOf(World w, UnitType type, int from, int to)
{
    float r = Tc(w, type).Range;
    if (r == 0) return 0;
    return r + (w.M.Elev[from] > w.M.Elev[to] ? w.C.HeightRangeBonus : 0);
}
