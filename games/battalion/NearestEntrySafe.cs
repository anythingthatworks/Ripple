int NearestEntrySafe(World w, int f, int t)
{
    int b = -1; var bs = float.MaxValue;
    foreach (var e in OwnEntries(w, f)) { var s = Hdist(w.M, e, t) + w.F[f].ThLog[e] * 20; if (s < bs) { bs = s; b = e; } }
    return b;
}
