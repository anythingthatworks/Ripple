// Phase 0: the tick starts (battle time advances); income, production, and new units with their bodies and trucks.
void EconomyTick(bool EconomyNow)
{
    if (!EconomyNow || Winner >= 0 || Map.N == 0 || Economy.Length < 2) return;
    var c = Settings;
    var w = MakeWorld(Map, c, Battle, AllUnits);
    w.T = SimTime + c.TickDt;
    EconomyPhase(w);
    SimTime = w.T;
    Tick += 1;
    Economy = [w.F[0].E, w.F[1].E];
    Events = MergeEvents(Events, w.Log);
    var ids = new int[w.Spawns.Count];
    for (var i = 0; i < w.Spawns.Count; i++)
    {
        var s = w.Spawns[i];
        var tc = c.Types[(int)s.Type];
        var e = Spawn();
        ids[i] = e.Id;
        UnitId[e] = e.Id;
        Unit[e] = s.Type;
        Side[e] = s.Side;
        Tile[e] = s.Tile;
        Strength[e] = 100;
        Supply[e] = tc.MaxSupply;
        Motion[e] = new MotionState();
        Plan[e] = new PlanState();
        Mind[e] = new MindState { Pending = [new Trig(w.T, "spawned", "")] };
        Combat[e] = new CombatState();
        Senses[e] = new SensesState();
        Wounds[e] = new WoundsState();
        Logi[e] = s.ForRequest >= 0 ? new LogiState { Owner = ids[s.ForRequest], Cargo = c.LogCapacity } : new LogiState();
        for (var slot = 0; slot < tc.Bodies; slot++)
        {
            var b = Spawn();
            Body[b] = new BodyInfo(e.Id, slot, 100);
        }
    }
    for (var i = 0; i < w.Spawns.Count; i++)
        if (w.Spawns[i].ForRequest >= 0) Logi[new Entity(ids[w.Spawns[i].ForRequest])] = new LogiState { Truck = ids[i] };
}
