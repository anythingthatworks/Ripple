int NearestRecoverSite(World w, UnitState u)
{
    int best = -1; float bs = float.MaxValue;
    foreach (int d in RecoverSites(w, u))
    {
        if (!Passable(w, u.Type, d)) continue;
        float s = Hdist(w.M, d, u.Tile) + w.F[u.Side].Th[d] * 20;
        if (s < bs) { bs = s; best = d; }
    }
    return best;
}
