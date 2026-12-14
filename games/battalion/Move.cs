// The testbed's movement: plans that follow something update their destination; routes are planned with A* and redone
// every RepathInterval or when blocked; enemy units block hexes, friendly ones only stop a unit parking on theirs. Reaching
// the destination (arrived) or finding no route there (no path) ends the plan.
void Move(World w, ref UnitState u, float dt)
{
    Config c = w.C;
    PlanState p = u.P;
    u.Moving = false;
    if (p.Follow && HasUnit(w, u.Owner)) p = p with { Dest = Un(w, HasUnit(w, p.Target) ? p.Target : NeediestSquad(w, u.Owner)).Tile };
    if (p.With >= 0 && HasUnit(w, p.With)) p = p with { Dest = FollowDest(w, u, Un(w, p.With)) };
    if (p.Dynamic)
    {
        u.Objective = ObjectiveFor(w, ref u);
        p = p with { Dest = AtTaskPoint(w, u) ? u.Tile : u.Objective };
    }
    if (p.Track)
    {
        if (w.F[u.Side].Contacts.TryGetValue(p.Target, out Contact tc)) p = p with { Dest = tc.Tile };
        else p = p with { StopAdj = false };
    }
    u.P = p;
    int dest = p.Dest;
    if (u.Sidestep && IsMid(u))
    {
        if (StepBlocked(w, u, u.NextTile) || ParkedFriend(w, u, u.NextTile) != 0) { u.Sidestep = false; ResolveMid(w, ref u, dt, dest, true); return; }
        Advance(w, ref u, dt);
        return;
    }
    if (IsMid(u) && dest >= 0 && u.PathDest != dest && !StepBlocked(w, u, u.NextTile) && Hdist(w.M, u.NextTile, dest) < Hdist(w.M, u.Tile, dest))
    {
        u.Path = [u.NextTile]; u.HasPath = true; u.PathDest = dest; u.RepathT = c.RepathInterval; // the target moved but this step still closes in
    }
    if (IsMid(u))
    {
        bool cont = dest >= 0 && u.HasPath && u.Path.Length > 0 && u.Path[0] == u.NextTile && u.PathDest == dest && !StepBlocked(w, u, u.NextTile);
        if (!cont) { ResolveMid(w, ref u, dt, dest, false); return; }
    }
    if (dest < 0) { u.HasPath = false; MakeRoom(w, ref u, dt); return; }
    if (!IsMid(u))
    {
        bool arrived = p.StopAdj ? Hdist(w.M, u.Tile, dest) <= 1 && !(Wet(w, u.Tile) && !Wet(w, dest) && !u.DryFail) : u.Tile == dest;
        if (arrived)
        {
            u.HasPath = false; u.BlockedT = 0;
            if (u.P.Moved && u.P.With < 0 && !(u.Type == UnitType.Log && p.Kind is "deliver" or "resupply" or "standby" or "disband" or "carry" or "fetch")) PlanOver(w, ref u, "arrived", $"{p.Kind} at {Tn(w, u.Tile)}");
            MakeRoom(w, ref u, dt);
            return;
        }
    }
    u.RepathT -= dt;
    if (!IsMid(u) && (u.PathDest != dest || u.RepathT <= 0 || ((!u.HasPath || u.Path.Length == 0) && !u.PathFail)))
    {
        int[] path = PathFor(w, u, dest, p.StopAdj, p.Kind is "deliver" or "standby", u.Tile);
        u.PathDest = dest;
        u.RepathT = c.RepathInterval;
        u.PathFail = path is null;
        u.HasPath = path is not null;
        u.Path = path is null ? ImmutableArray<int>.Empty : [.. path];
        if (path is null && p.StopAdj && Wet(w, u.Tile) && Hdist(w.M, u.Tile, dest) <= 1) u.DryFail = true;
        if (path is null && u.P.With < 0) PlanOver(w, ref u, "no path", $"to {Tn(w, dest)}");
        if (path is null || path.Length == 0) return;
    }
    if (u.Path.Length == 0) return;
    int nx = u.Path[0];
    if (IsMid(u) && nx != u.NextTile) { ResolveMid(w, ref u, dt, dest, false); return; }
    if (nx == dest && !p.StopAdj && u.Type != UnitType.Log && ParkedFriend(w, u, nx) != 0 && !(u.Type == UnitType.Inf && u.MustOccupy && !ParkedInfAt(w, u, nx)))
    {
        if (IsMid(u)) { ResolveMid(w, ref u, dt, dest, true); return; }
        u.HasPath = false; u.BlockedT = 0; u.HoldAdj = true; u.NextTile = -1;
        return;
    }
    if (StepBlocked(w, u, nx))
    {
        if (!IsMid(u)) u.NextTile = -1;
        u.BlockedT += dt;
        u.BlockTile = nx;
        if (u.BlockedT > c.BlockRepath && !u.Rerouted) { u.HasPath = false; u.RepathT = 0; u.Rerouted = true; }
        return;
    }
    if (float.IsPositiveInfinity(MoveCost(w, u.Type, u.Tile, nx))) { u.HasPath = false; u.NextTile = -1; return; }
    u.NextTile = nx;
    u.Rerouted = false;
    Advance(w, ref u, dt);
    if (u.NextTile < 0) u.BlockTile = -1;
}
