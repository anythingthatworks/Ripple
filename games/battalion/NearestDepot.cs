int NearestDepot(World w, int f, int t)
{
    int best = -1; float bs = float.MaxValue;
    foreach (int d in DepotsOf(w, f)) { float s = Hdist(w.M, d, t) + w.F[f].Th[d] * 20; if (s < bs) { bs = s; best = d; } }
    return best;
}
