int NearestEntrySafe(World w, int f, int t)
{
    int b = -1; float bs = float.MaxValue;
    foreach (int e in OwnEntries(w, f)) { float s = Hdist(w.M, e, t) + w.F[f].ThLog[e] * 20; if (s < bs) { bs = s; b = e; } }
    return b;
}
