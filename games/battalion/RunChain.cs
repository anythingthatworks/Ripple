// One trigger's response chain: the first node that produces a plan wins (null: none did). The first planning trigger of a
// decision chooses the objective again. Hold: the unit is committed and a sight trigger does not re-decide it.
(PlanState Plan, bool Hold) RunChain(World w, ref UnitState u, Ctx k, string trig, ImmutableArray<string>.Builder notes, ref bool picked)
{
    bool planning = IsPlanning(trig);
    bool fight = trig is "sees new enemy" or "saw friendly take damage" or "sees friendly that sees enemy";
    bool committed = u.P.Node is "attack" or "withdraw" or "retreat" or "resupply" or "dodge" or "scoot";
    bool hold = u.Type != UnitType.Log && fight && committed && !u.P.Done;
    if (u.Type != UnitType.Log)
    {
        if (planning && !picked) { PickGoal(w, ref u); picked = true; }
        u.Objective = ObjectiveFor(w, ref u);
    }
    if (hold) return (null, true);
    PlanState plan = null;
    foreach (string id in Responses(u.Type, trig).Where(id => !(w.C.Mission && id == "withdraw"))) // the mission's defenders hold their ground however many come at them
    {
        if (plan is not null) { notes.Add($"{id}: skip"); continue; }
        (bool ok, PlanState p, string note) = RunNode(w, ref u, k, id);
        if (ok && p is not null) { plan = p with { Node = id, T = w.T }; notes.Add($"{id}: TAKEN ({note})"); }
        else notes.Add($"{id}: {(ok ? "no plan" : "fail")} ({note})");
    }
    return (plan, false);
}
