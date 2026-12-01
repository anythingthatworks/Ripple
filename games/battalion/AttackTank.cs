// v3 tanks hunt: the most valuable reachable target within HuntScan (a supply truck, a weakened, isolated or pinned unit, the
// one our infantry is assaulting); move to the best firing hex on it (a truck: drive onto it).
(bool, PlanState, string) AttackTank(World w, UnitState u, Ctx k)
{
    var c = w.C;
    var f = FactsOf(w, u, k);
    var ast = AssaultTargets(w, u.Side);
    var cand = ImmutableArray.CreateBuilder<(Contact C, float V)>();
    foreach (var e in k.Known)
    {
        if (!e.Seen || e.Heard) continue;
        var d = Hdist(w.M, u.Tile, e.Tile);
        if (d > c.HuntScan) continue;
        var iso = e.Type == UnitType.Log || Isolated(w, e, k);
        if (e.Type == UnitType.Log) { if (w.F[u.Side].Th[e.Tile] > 0.6f) continue; }
        else if (f.Odds < c.BreakOdds * 1.6f && !iso) continue;
        var v = 1 + (e.Type == UnitType.Log ? c.LogBonus : 0) + (e.Strength < 50 ? c.WeakBonus : 0) + (iso ? c.IsoBonus : 0) +
                (PinnedBy(w, u.Side, e.Id) ? 1 : 0) + (ast.Contains(e.Id) ? 1.5f : 0) - 0.15f * d;
        cand.Add((e, v));
    }
    var me = u;
    foreach (var (e, v) in cand.OrderByDescending(x => x.V).ThenBy(x => x.C.Id).Take(3))
    {
        if (e.Type == UnitType.Log)
            return (true, new PlanState { Kind = "skirmish", Dest = e.Tile, Target = e.Id, Track = true, Why = $"hunt supply truck #{e.Id}" }, "truck");
        var best = SearchHex(w, u, k, e.Tile, h =>
        {
            var d = Hdist(w.M, h, e.Tile);
            return d >= 1 && d <= RangeOf(w, UnitType.Tank, h, e.Tile) && SeeLine(w, h, e.Tile);
        }, -1);
        if (best >= 0)
            return (true, new PlanState { Kind = "skirmish", Dest = best, Target = e.Id, Why = $"hunt #{e.Id} {e.Type} from {Tn(w, best)} (value {v:0.00})" }, $"value {v:0.00}");
    }
    return (false, null, $"{cand.Count} candidate(s), odds {Odds(f.Odds)}");
}
