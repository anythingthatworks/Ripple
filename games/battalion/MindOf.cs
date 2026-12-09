MindState MindOf(UnitState u) => new MindState
{
    GoalId = u.GoalId, GoalMode = u.GoalMode, Objective = u.Objective, MustOccupy = u.MustOccupy, LastDecideT = u.LastDecideT,
    Pending = u.Pending, Trigger = u.TrigName, Chain = u.Chain, Lead = u.Lead, Slot = u.Slot,
};
