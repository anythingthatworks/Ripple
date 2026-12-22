// What a unit is doing: a kind (assault, retreat, dig, skirmish, fire, deploy, relocate, goal, deliver, ...), where to (a hex),
// which decision node chose it and why. Dynamic plans follow the goal's task point every tick; Track follows a target contact;
// Follow follows the owning platoon (supply trucks). With: the lead squad a follower squad keeps formation on (-1: none).
// Post: the strategy node its battalion holds or is marching to (StratNode.Id, -1: none).
// Aim: the centre of the enemy point a post faces, which a battery there shells (-1: none).
record PlanState
{
    public string Kind { get; init; } = "wait";
    public int Dest { get; init; } = -1;
    public string Node { get; init; } = "";
    public int Target { get; init; } = -1;
    public bool StopAdj { get; init; }
    public bool Safe { get; init; }
    public bool Track { get; init; }
    public bool Follow { get; init; }
    public bool Dynamic { get; init; }
    public float Until { get; init; } = -1;
    public bool UntilNoContact { get; init; }
    public string Why { get; init; } = "";
    public bool Done { get; init; }
    public bool Moved { get; init; }
    public float T { get; init; }
    public int With { get; init; } = -1;
    public int Aim { get; init; } = -1;
    public int Post { get; init; } = -1;
    // A patrol's count of waypoints walked (PatrolPhase; -1: none yet).
    public int Step { get; init; } = -1;
}
