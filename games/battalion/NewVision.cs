// Hexes visible from h that no unit of u's side (other than u) sees now.
int NewVision(World w, UnitState u, int h, bool[] ownVis)
{
    var vc = w.F[u.Side].VisCnt;
    var n = 0;
    foreach (var t in InRadius(w.M, h, w.C.Vision))
        if (SeeLine(w, h, t) && vc[t] - (ownVis[t] ? 1 : 0) <= 0) n++;
    return n;
}
