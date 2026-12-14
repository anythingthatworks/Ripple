// A unit's chosen objective (GoalId, GoalMode CAPTURE / DEFEND), the task point it works toward, the triggers waiting for its
// next decision, the decision behind its plan (which trigger, which response chain and what each node did), and its last few triggers with what came of each (Recent). Lead: the lead squad of its
// battalion (its own id when it leads; -1 for units outside a battalion); Slot: its place in the battalion (0 leads). Call: what it is called, its battalion's number and its own letter (3B).
// Assaulter: it is of a battalion that storms towns (AssaultPhase).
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
    public ImmutableArray<string> Recent { get; init; } = ImmutableArray<string>.Empty;
    public int Lead { get; init; } = -1;
    public int Slot { get; init; }
    public string Call { get; init; } = "";
    public bool Assaulter { get; init; }
}
