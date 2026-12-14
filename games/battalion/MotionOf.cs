MotionState MotionOf(UnitState u) => new MotionState
{
    NextTile = u.NextTile, Prog = u.Prog, Path = u.Path, HasPath = u.HasPath, PathDest = u.PathDest, RepathT = u.RepathT,
    BlockedT = u.BlockedT, BlockTile = u.BlockTile, PathFail = u.PathFail, Rerouted = u.Rerouted, Moving = u.Moving, LastMoveT = u.LastMoveT,
    StillT = u.StillT, HoldAdj = u.HoldAdj, DryFail = u.DryFail, Sidestep = u.Sidestep, Ride = u.Ride, RideT = u.RideT, WalkUntil = u.WalkUntil,
};
