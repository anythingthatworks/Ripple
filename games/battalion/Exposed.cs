// Whether a known enemy can see hex h (concealing hexes only up close).
bool Exposed(World w, int h, Ctx k)
{
    foreach (Contact e in k.CombatKnown)
    {
        int d = Hdist(w.M, e.Tile, h);
        if (d <= w.C.Vision && SeeLine(w, e.Tile, h) && !(ConcealingHex(w, h) && d > w.C.ConcealSpotRange)) return true;
    }
    return false;
}
