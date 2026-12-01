// A unit's chosen objective (GoalId, GoalMode CAPTURE / DEFEND), the task point it works toward, the triggers waiting for its
// next decision, and the last decision: which trigger, which response chain and what each node did.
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
}
