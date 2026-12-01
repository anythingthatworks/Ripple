// Income from the base and owned oil fields, production from the base and owned factories; production buys the next unit
// (with its own supply truck) at the next entry road, while under UnitCap.
void EconomyPhase(World w)
{
    var c = w.C;
    var dt = c.TickDt * c.Pace;
    var m = w.M;
    foreach (var f in w.F)
    {
        int oil = 0, facts = 0;
        foreach (var p in m.Pois)
        {
            if (w.Owner[p] != f.F) continue;
            if (m.Feat[p] == Feature.Oil) oil++;
            if (m.Feat[p] == Feature.Factory) facts++;
        }
        var e = f.E;
        var sr = c.BaseSupplyIncome + c.OilIncome * oil;
        var pr = c.BaseProd + c.FactoryProd * facts;
        e = e with { Oil = oil, Facts = facts, SupplyRate = sr, Supply = e.Supply + sr * dt, ProdRate = pr, Prod = Math.Min(e.Prod + pr * dt, 1500) };
        var (type, n) = NextBuild(w, f.F);
        e = e with { NextType = type };
        f.E = e;
        if (n >= c.UnitCap || e.Prod < Tc(w, type).Cost) continue;
        var ents = OwnEntries(w, f.F);
        if (ents.Length == 0) continue;
        var ent = ents[e.SpawnK % ents.Length];
        f.E = e with { SpawnK = e.SpawnK + 1 };
        var tile = -1;
        foreach (var t in InRadius(m, ent, 4).OrderBy(t => Hdist(m, t, ent)).ThenBy(t => t))
        {
            if (w.Occ[t] != 0 || !Passable(w, type, t)) continue;
            tile = t;
            break;
        }
        if (tile < 0) continue;
        w.Occ[tile] = int.MaxValue; // taken by the new unit
        w.Spawns.Add(new SpawnReq(type, f.F, tile, -1));
        w.Spawns.Add(new SpawnReq(UnitType.Log, f.F, ent, w.Spawns.Count - 1));
        f.E = f.E with { Prod = f.E.Prod - Tc(w, type).Cost };
        LogEvent(w, $"{SideName(f.F)} {type} built");
    }
}
