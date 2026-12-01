bool ArtCanHit(World w, int from, int to)
{
    var d = Hdist(w.M, from, to);
    return d >= Tc(w, UnitType.Art).MinRange && d <= RangeOf(w, UnitType.Art, from, to);
}
