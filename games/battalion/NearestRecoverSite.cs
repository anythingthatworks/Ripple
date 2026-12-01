int NearestRecoverSite(World w, UnitState u)
{
    int best = -1; var bs = float.MaxValue;
    foreach (var d in RecoverSites(w, u))
    {
        if (!Passable(w, u.Type, d)) continue;
        var s = Hdist(w.M, d, u.Tile) + w.F[u.Side].Th[d] * 20;
        if (s < bs) { bs = s; best = d; }
    }
    return best;
}
