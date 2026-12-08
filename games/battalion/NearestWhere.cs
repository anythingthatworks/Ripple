int NearestWhere(World w, int t, int r, Func<int, bool> ok)
{
    int best = t, bd = int.MaxValue;
    foreach (int h in InRadius(w.M, t, r)) if (ok(h)) { int d = Hdist(w.M, h, t); if (d < bd) { bd = d; best = h; } }
    return best;
}
