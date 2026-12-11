// Testbed v1 artillery targeting (the fallback when the planned target is out of reach): power, seen, near our units.
int PickArtTarget(World w, UnitState u, Contact[] known)
{
    int best = -1; float bs = float.NegativeInfinity;
    foreach (Contact c in known)
    {
        if (c.Heard || !ArtCanHit(w, u.Tile, c.Tile)) continue;
        float s = Pow(w, c.Type) * (c.Seen ? 1 : 0.5f) + (c.Type == UnitType.Log ? -0.5f : 0);
        if (w.U.Any(f => f.Alive && f.Side == u.Side && f.Type != UnitType.Log && Hdist(w.M, f.Tile, c.Tile) <= 8)) s += 1;
        if (s > bs) { bs = s; best = c.Id; }
    }
    return best;
}
