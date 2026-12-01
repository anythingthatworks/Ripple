int NearestEnemyDist(World w, Ctx k, int t)
{
    var m = 99;
    foreach (var e in k.CombatKnown) m = Math.Min(m, Hdist(w.M, e.Tile, t));
    return m;
}
