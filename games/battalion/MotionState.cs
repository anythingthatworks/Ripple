// Where a unit is going and how far along: Tile to NextTile at Prog (0..1), the route, and the movement bookkeeping.
record MotionState
{
    public int NextTile { get; init; } = -1;
    public float Prog { get; init; }
    public ImmutableArray<int> Path { get; init; } = ImmutableArray<int>.Empty;
    // False: no route (none planned yet, or dropped to plan a new one).
    public bool HasPath { get; init; }
    public int PathDest { get; init; } = -1;
    public float RepathT { get; init; }
    public float BlockedT { get; init; }
    public int BlockTile { get; init; } = -1;
    public bool PathFail { get; init; }
    public bool Rerouted { get; init; }
    public bool Moving { get; init; }
    public float LastMoveT { get; init; } = -99;
    public float StillT { get; init; }
    public bool HoldAdj { get; init; }
    public bool DryFail { get; init; }
    public bool Sidestep { get; init; }
    // The truck unit a squad rides (-1: on foot); when the truck drives off with it (for the truck too); and until when it goes on foot whatever else (RidePhase).
    public int Ride { get; init; } = -1;
    public float RideT { get; init; } = -99;
    public float WalkUntil { get; init; } = -99;
}
