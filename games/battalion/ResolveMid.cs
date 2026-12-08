// A unit caught between hexes when its plan changes: it finishes the step if the hex it is entering is free and no further
// from the new destination, otherwise it turns round (the testbed's exact re-targeting, simplified to these two choices).
void ResolveMid(World w, ref UnitState u, float dt, int dest, bool forceBack)
{
    int a = u.Tile, b = u.NextTile;
    bool canB = !forceBack && Passable(w, u.Type, b) && !StepBlocked(w, u, b);
    bool toB = canB && (dest < 0 ? u.Prog >= 0.5f : Hdist(w.M, b, dest) <= Hdist(w.M, a, dest));
    if (!toB)
    {
        u.Tile = b;
        u.NextTile = a;
        u.Prog = 1 - u.Prog;
    }
    u.Path = [u.NextTile];
    u.HasPath = true;
    u.PathDest = dest;
    u.RepathT = w.C.RepathInterval;
    Advance(w, ref u, dt);
}
