// Where a truck waits for its battalion, or backs off to when threatened: a safe hex about LogWaitDist from the lead squad (from the
// truck itself when it has no battalion), on its own side's side, out of reach of the enemies it knows of; -1 if there is none within twice that.
int TruckSpot(World w, UnitState u, Ctx k)
{
    Config c = w.C;
    int at = HasUnit(w, u.Owner) ? Un(w, u.Owner).Tile : u.Tile;
    int best = -1;
    float bs = float.MaxValue;
    foreach (int h in InRadius(w.M, at, 2 * c.LogWaitDist))
    {
        float s = Math.Abs(Hdist(w.M, h, at) - c.LogWaitDist) + Hdist(w.M, h, w.F[u.Side].Base) * 0.2f + Hdist(w.M, h, u.Tile) * 0.1f;
        if (s >= bs || UnsafeFor(w, u.Side, h) || !Passable(w, UnitType.Log, h) || NearestEnemyDist(w, k, h) <= c.LogFleeRadius + 2) continue;
        bs = s;
        best = h;
    }
    return best;
}
