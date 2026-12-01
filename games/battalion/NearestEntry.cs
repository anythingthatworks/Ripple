int NearestEntry(World w, int f, int t)
{
    int b = -1, bd = int.MaxValue;
    foreach (var e in OwnEntries(w, f)) { var d = Hdist(w.M, e, t); if (d < bd) { bd = d; b = e; } }
    return b >= 0 ? b : w.F[f].Base;
}
