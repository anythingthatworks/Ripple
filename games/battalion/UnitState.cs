// One unit as a phase works on it: every component flattened into one mutable value (the testbed's unit object). Phases
// read units through Units, work on UnitState copies, and write the components back.
record struct UnitState
{
    public int Id { get; set; }
    public UnitType Type { get; set; }
    public int Side { get; set; }
    public int Tile { get; set; }
    public float Strength { get; set; }
    public float Supply { get; set; }
    public bool Alive { get; set; }
    // motion
    public int NextTile { get; set; }
    public float Prog { get; set; }
    public ImmutableArray<int> Path { get; set; }
    public bool HasPath { get; set; }
    public int PathDest { get; set; }
    public float RepathT { get; set; }
    public float BlockedT { get; set; }
    public int BlockTile { get; set; }
    public bool PathFail { get; set; }
    public bool Rerouted { get; set; }
    public bool Moving { get; set; }
    public float LastMoveT { get; set; }
    public float StillT { get; set; }
    public bool HoldAdj { get; set; }
    public bool DryFail { get; set; }
    public bool Sidestep { get; set; }
    public int Ride { get; set; }
    public float RideT { get; set; }
    public float WalkUntil { get; set; }
    // plan
    public PlanState P { get; set; }
    // mind
    public int GoalId { get; set; }
    public string GoalMode { get; set; }
    public int Objective { get; set; }
    public bool MustOccupy { get; set; }
    public float LastDecideT { get; set; }
    public ImmutableArray<Trig> Pending { get; set; }
    public string TrigName { get; set; }
    public string Chain { get; set; }
    public ImmutableArray<string> Recent { get; set; }
    public int Lead { get; set; }
    public int Slot { get; set; }
    public string Call { get; set; }
    public bool Assaulter { get; set; }
    // combat
    public float Cool { get; set; }
    public float Supp { get; set; }
    public float Entrench { get; set; }
    public float Setup { get; set; }
    public bool Revealed { get; set; }
    public int Volleys { get; set; }
    public float LastFired { get; set; }
    public int AimUnit { get; set; }
    public int AimTile { get; set; }
    public int Focus { get; set; }
    public bool Recovering { get; set; }
    public float DownUntil { get; set; }
    public float BleedUntil { get; set; }
    // senses
    public ImmutableArray<int> Vis { get; set; }
    public ImmutableArray<int> Spot { get; set; }
    public ImmutableArray<int> SpotPrev { get; set; }
    public bool SawSpotter { get; set; }
    public float LastContactT { get; set; }
    // wounds
    public float LastHitT { get; set; }
    public int LastHitBy { get; set; }
    public float LastUnseenArtT { get; set; }
    public float LastRelocateT { get; set; }
    public int AbandonTile { get; set; }
    public float AbandonT { get; set; }
    public ImmutableArray<HitRec> Hits { get; set; }
    public int Kills { get; set; }
    public float Fit { get; set; }
    // logistics
    public int Owner { get; set; }
    public int Truck { get; set; }
    public float Cargo { get; set; }
    public float Delivered { get; set; }
}
