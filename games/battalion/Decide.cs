// Runs the response chain of the most urgent trigger. A unit already attacking, withdrawing, recovering, resupplying,
// dodging or scooting is not re-decided by sight triggers, only by its own exit or by damage. Mind.Chain records what every
// node said, for the editor.
void Decide(World w, ref UnitState u, ImmutableArray<Trig> reasons)
{
    var trig = PrimaryTrigger(reasons);
    var planning = trig is "objective complete" or "orders released" or "spawned";
    var k = MakeCtx(w, u);
    var fight = trig is "sees new enemy" or "saw friendly take damage" or "sees friendly that sees enemy";
    var committed = u.P.Node is "attack" or "withdraw" or "recover" or "supply" or "dodge" or "scoot";
    var holdC = u.Type != UnitType.Log && fight && committed && !u.P.Done;
    var chain = holdC ? [] : Responses(u.Type, trig);
    if (u.Type != UnitType.Log)
    {
        if (planning) PickGoal(w, ref u);
        u.Objective = ObjectiveFor(w, ref u);
    }
    var notes = ImmutableArray.CreateBuilder<string>();
    PlanState plan = null;
    foreach (var id in chain)
    {
        if (plan is not null) { notes.Add($"{id}: skip"); continue; }
        var (ok, p, note) = RunNode(w, ref u, k, id);
        if (ok && p is not null) { plan = p with { Node = id, T = w.T }; notes.Add($"{id}: TAKEN ({note})"); }
        else notes.Add($"{id}: {(ok ? "no plan" : "fail")} ({note})");
    }
    var kept = false;
    if (plan is null)
    {
        if (planning) plan = new PlanState { Kind = "wait", Node = "(none)", T = w.T, Why = "no planning node produced a plan" };
        else kept = true;
    }
    if (!kept) u.P = plan;
    u.LastDecideT = w.T;
    u.TrigName = trig;
    u.Chain = (holdC ? $"committed to {u.P.Node}: sight triggers do not re-decide" : string.Join(" → ", notes)) + (kept ? " → kept plan" : "");
}
