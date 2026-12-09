// A battalion's last decision, as the in-game debug overlay draws it: which unit was asked about (Unit) and its battalion's
// lead squad, its squads, where the lead is, the objective it chose (Goal*, metres), its plan and where that takes it
// (Dest*), the trigger, every node's note of the decision behind its plan, its last few triggers and what came of each, and how it scored every objective it could choose.
record NetDecision(int Unit, int Lead, int Side, UnitType Kind, float Strength, ImmutableArray<int> Squads, float X, float Z,
    string GoalMode, string GoalKind, float GoalX, float GoalZ, bool HasGoal, string Plan, string Node, string Why, string Trigger,
    float DestX, float DestZ, bool HasDest, ImmutableArray<string> Chain, ImmutableArray<NetGoalMark> Goals, ImmutableArray<string> Recent);
