// v3 infantry: assault a seen enemy within range + Search: a pinned one at odds ≥ PinnedOdds, any at ≥ AttackOdds;
// prefer pinned, then weakest, then nearest.
(bool, PlanState, string) AttackInf(World w, UnitState u, Ctx k)
{
    var c = w.C;
    var f = FactsOf(w, u, k);
    Contact best = null;
    float bs = float.NegativeInfinity;
    foreach (var e in k.CombatKnown.OrderBy(e => e.Id))
    {
        if (!e.Seen) continue;
        var d = Hdist(w.M, u.Tile, e.Tile);
        if (d > Tc(w, UnitType.Inf).Range + c.Search) continue;
        var pin = PinnedBy(w, u.Side, e.Id);
        if (f.Odds < (pin ? c.PinnedOdds : c.AttackOdds)) continue;
        var sc = (pin ? 10 : 0) + (100 - e.Strength) / 10 - d;
        if (sc > bs) { bs = sc; best = e; }
    }
    var note = $"odds {Odds(f.Odds)}";
    if (best is null) return (false, null, note);
    return (true, new PlanState { Kind = "assault", Dest = best.Tile, Target = best.Id, Track = true, StopAdj = true,
        Why = $"assault #{best.Id}{(PinnedBy(w, u.Side, best.Id) ? " (pinned)" : "")} at odds {Odds(f.Odds)}" }, note);
}
