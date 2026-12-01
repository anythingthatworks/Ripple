// The best-scoring free hex within Search of center (u's hex by default) that keep allows, or -1.
int SearchHex(World w, UnitState u, Ctx k, int goal, Func<int, bool> keep, int center)
{
    var ownVis = new bool[w.M.N];
    foreach (var t in u.Vis) ownVis[t] = true;
    int best = -1; var bs = float.NegativeInfinity;
    foreach (var h in InRadius(w.M, center >= 0 ? center : u.Tile, w.C.Search).Order())
    {
        if (!FreeFor(w, u, h)) continue;
        if (keep is not null && !keep(h)) continue;
        var s = HexScore(w, u, k, h, goal, ownVis);
        if (s > bs) { bs = s; best = h; }
    }
    return best;
}
