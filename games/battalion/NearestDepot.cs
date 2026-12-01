int NearestDepot(World w, int f, int t)
{
    int best = -1; var bs = float.MaxValue;
    foreach (var d in DepotsOf(w, f)) { var s = Hdist(w.M, d, t) + w.F[f].Th[d] * 20; if (s < bs) { bs = s; best = d; } }
    return best;
}
