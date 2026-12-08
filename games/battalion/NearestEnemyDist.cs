int NearestEnemyDist(World w, Ctx k, int t)
{
    int m = 99;
    foreach (Contact e in k.CombatKnown) m = Math.Min(m, Hdist(w.M, e.Tile, t));
    return m;
}
