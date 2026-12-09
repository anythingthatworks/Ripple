// A unit answers its waiting triggers, most urgent first (TriggerOrder): each trigger's response chain runs until one produces a
// plan. A unit retreating, withdrawing, resupplying, dodging, scooting or attacking does not answer sight triggers. A plan
// that is what the unit is already doing changes nothing; a finished plan with no new one becomes a wait. Chain and Trigger
// keep the decision behind the current plan; Recent, the last few triggers and what came of each.
void Decide(World w, ref UnitState u, ImmutableArray<Trig> reasons)
{
    Ctx k = MakeCtx(w, u);
    ImmutableArray<string>.Builder notes = ImmutableArray.CreateBuilder<string>();
    PlanState plan = null;
    string used = "";
    bool picked = false;
    foreach (string trig in TriggerOrder(reasons))
    {
        string detail = reasons.First(r => r.Kind == trig).Detail;
        string name = detail == "" ? trig : $"{trig} ({detail})";
        if (plan is not null) { notes.Add($"{name}: answered already"); continue; }
        notes.Add($"{name}:");
        (PlanState p, bool hold) = RunChain(w, ref u, k, trig, notes, ref picked);
        if (hold) notes.Add($"committed to {u.P.Node}: does not answer");
        if (p is not null) { plan = p; used = name; }
    }
    if (plan is null && (u.P.Done || u.P.Node == "" || reasons.Any(r => IsPlanning(r.Kind))) && !(u.P.Node == "(none)" && !u.P.Done))
    {
        plan = new PlanState { Kind = "wait", Node = "(none)", T = w.T, Why = "no node produced a plan" };
        used = string.Join(", ", TriggerOrder(reasons));
    }
    bool same = plan is not null && !u.P.Done && plan.Node == u.P.Node && plan.Kind == u.P.Kind && plan.Dest == u.P.Dest && plan.Target == u.P.Target;
    string fails = string.Join("; ", notes.Where(n => n.Contains(": fail") || n.Contains(": no plan")));
    string outcome = plan is null ? "kept plan" : same ? $"already {plan.Kind} ({plan.Node})" : $"{plan.Kind} by {plan.Node}";
    string line = $"{w.T:0}s {string.Join(", ", TriggerOrder(reasons))} → {outcome}{(fails != "" && (plan is null || same) ? $" [{fails}]" : "")}";
    u.Recent = u.Recent.Insert(0, line.Length > 220 ? line[..220] + "…" : line);
    if (u.Recent.Length > 6) u.Recent = u.Recent.RemoveAt(6);
    u.LastDecideT = w.T;
    if (plan is null || same) return;
    u.P = plan;
    u.TrigName = used;
    u.Chain = string.Join(" → ", notes);
}
