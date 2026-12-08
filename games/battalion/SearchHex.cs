// The best-scoring free hex within Search of center (u's hex by default) that keep allows, or -1.
int SearchHex(World w, UnitState u, Ctx k, int goal, Func<int, bool> keep, int center)
{
    bool[] ownVis = new bool[w.M.N];
    foreach (int t in u.Vis) ownVis[t] = true;
    int best = -1; float bs = float.NegativeInfinity;
    foreach (int h in InRadius(w.M, center >= 0 ? center : u.Tile, w.C.Search).Order())
    {
        if (!FreeFor(w, u, h)) continue;
        if (keep is not null && !keep(h)) continue;
        float s = HexScore(w, u, k, h, goal, ownVis);
        if (s > bs) { bs = s; best = h; }
    }
    return best;
}
