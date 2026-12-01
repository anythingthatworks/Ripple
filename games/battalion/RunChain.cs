// One trigger's response chain: the first node that produces a plan wins (null: none did). Planning triggers choose the
// objective first. Hold: the unit is committed and a sight trigger does not re-decide it.
(PlanState Plan, bool Hold) RunChain(World w, ref UnitState u, Ctx k, string trig, ImmutableArray<string>.Builder notes)
{
    var planning = IsPlanning(trig);
    var fight = trig is "sees new enemy" or "saw friendly take damage" or "sees friendly that sees enemy";
    var committed = u.P.Node is "attack" or "withdraw" or "recover" or "supply" or "dodge" or "scoot";
    var hold = u.Type != UnitType.Log && fight && committed && !u.P.Done;
    if (u.Type != UnitType.Log)
    {
        if (planning) PickGoal(w, ref u);
        u.Objective = ObjectiveFor(w, ref u);
    }
    if (hold) return (null, true);
    PlanState plan = null;
    foreach (var id in Responses(u.Type, trig))
    {
        if (plan is not null) { notes.Add($"{id}: skip"); continue; }
        var (ok, p, note) = RunNode(w, ref u, k, id);
        if (ok && p is not null) { plan = p with { Node = id, T = w.T }; notes.Add($"{id}: TAKEN ({note})"); }
        else notes.Add($"{id}: {(ok ? "no plan" : "fail")} ({note})");
    }
    return (plan, false);
}
