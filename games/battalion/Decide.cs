// Runs the response chain of the most urgent trigger. A unit already attacking, withdrawing, recovering, resupplying,
// dodging or scooting is not re-decided by sight triggers, only by its own exit or by damage. When that chain plans nothing
// but a planning trigger (spawned, objective complete) came in the same batch, the planning chain runs next, so a planning
// trigger is never lost behind a more urgent one (a new unit that sees a friendly hit still gets its first orders).
// Mind.Chain records what every node said, for the editor.
void Decide(World w, ref UnitState u, ImmutableArray<Trig> reasons)
{
    string trig = PrimaryTrigger(reasons);
    Ctx k = MakeCtx(w, u);
    ImmutableArray<string>.Builder notes = ImmutableArray.CreateBuilder<string>();
    (PlanState plan, bool holdC) = RunChain(w, ref u, k, trig, notes);
    string used = trig;
    if (plan is null && !IsPlanning(trig))
    {
        string pending = reasons.Select(r => r.Kind).FirstOrDefault(IsPlanning) ?? (u.P.Node == "" ? "spawned" : null);
        if (pending is not null)
        {
            notes.Add($"then {pending}:");
            (plan, _) = RunChain(w, ref u, k, pending, notes);
            used = $"{trig}, then {pending}";
            if (plan is null) plan = new PlanState { Kind = "wait", Node = "(none)", T = w.T, Why = "no planning node produced a plan" };
        }
    }
    bool kept = false;
    if (plan is null)
    {
        if (IsPlanning(trig)) plan = new PlanState { Kind = "wait", Node = "(none)", T = w.T, Why = "no planning node produced a plan" };
        else kept = true;
    }
    if (!kept) u.P = plan;
    u.LastDecideT = w.T;
    u.TrigName = used;
    u.Chain = (holdC ? $"committed to {u.P.Node}: sight triggers do not re-decide" : string.Join(" → ", notes)) + (kept ? " → kept plan" : "");
}
