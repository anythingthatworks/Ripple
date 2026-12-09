// A unit's chosen objective (GoalId, GoalMode CAPTURE / DEFEND), the task point it works toward, the triggers waiting for its
// next decision, and the last decision: which trigger, which response chain and what each node did. Lead: the lead squad of its
// battalion (its own id when it leads; -1 for units outside a battalion); Slot: its place in the battalion (0 leads).
record MindState
{
    public int GoalId { get; init; } = -1;
    public string GoalMode { get; init; } = "";
    public int Objective { get; init; } = -1;
    public bool MustOccupy { get; init; }
    public float LastDecideT { get; init; } = -1e9f;
    public ImmutableArray<Trig> Pending { get; init; } = ImmutableArray<Trig>.Empty;
    public string Trigger { get; init; } = "";
    public string Chain { get; init; } = "";
    public int Lead { get; init; } = -1;
    public int Slot { get; init; }
}
