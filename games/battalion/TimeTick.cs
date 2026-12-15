// Phase 0: the tick starts (battle time advances; the great gun fires when its time comes); on the first tick the starting battalions deploy, and
// every Config.ReinforceSeconds each side gets another (squads with their bodies, and two trucks each platoon).
void TimeTick(Rising TimeNow)
{
    if (Winner >= 0 || Map.N == 0 || Sides.Length < 2) return;
    Config c = Settings;
    World w = MakeWorld(Map, c, Battle, AllUnits);
    w.T = SimTime + c.TickDt;
    OpenPhase(w, LiveStrategy, SimTime, Layout);
    SimTime = w.T;
    Tick += 1;
    Sides = [w.F[0].S, w.F[1].S];
    if (c.Mission && SimTime >= Gun.Next && Gun.Hp > 0) Gun = Gun with { Last = SimTime, Next = SimTime + c.GunEvery, Shots = Gun.Shots + 1 }; // the great gun fires
    Events = MergeEvents(Events, w.Log);
    int[] ids = new int[w.Spawns.Count];
    for (int i = 0; i < w.Spawns.Count; i++)
    {
        SpawnReq s = w.Spawns[i];
        TypeCfg tc = c.Types[(int)s.Type];
        Entity e = Spawn();
        ids[i] = e.Id;
        UnitId[e] = e.Id;
        Unit[e] = s.Type;
        Side[e] = s.Side;
        Tile[e] = s.Tile;
        Strength[e] = 100;
        Supply[e] = tc.MaxSupply;
        Motion[e] = new MotionState();
        int lead = s.Type == UnitType.Log ? -1 : s.Lead >= 0 ? ids[s.Lead] : e.Id;
        Plan[e] = s.Orders ?? new PlanState();
        Mind[e] = new MindState { Pending = s.Dug ? ImmutableArray<Trig>.Empty : [new Trig(w.T, "spawned", "")], Trigger = s.Dug ? "deployed" : "", Lead = lead, Slot = s.Slot, Call = s.Call, Assaulter = s.Assaulter };
        Combat[e] = new CombatState { Entrench = s.Dug ? 0.6f * tc.MaxEntrench : 0 };
        Senses[e] = new SensesState();
        Wounds[e] = new WoundsState();
        Logi[e] = s.ForRequest >= 0 || s.ForUnit >= 0 ? new LogiState { Owner = s.ForUnit >= 0 ? s.ForUnit : ids[s.ForRequest], Cargo = c.LogCapacity } : new LogiState();
        for (int slot = 0; slot < tc.Bodies; slot++)
        {
            Entity b = Spawn();
            Body[b] = new BodyInfo(e.Id, slot, 100);
        }
    }
    for (int i = 0; i < w.Spawns.Count; i++)
    {
        int lead = w.Spawns[i].ForRequest;
        if (lead >= 0)
        {
            Logi[new Entity(ids[lead])] = new LogiState { Truck = ids[i] };
            for (int k = 0; k < w.Spawns.Count; k++)
                if (w.Spawns[k].Ride && (k == lead || w.Spawns[k].Lead == lead)) Motion[new Entity(ids[k])] = new MotionState { Ride = ids[i], Moving = true };
        }
        if (w.Spawns[i].ForUnit >= 0) Logi[new Entity(w.Spawns[i].ForUnit)] = Logi[new Entity(w.Spawns[i].ForUnit)] with { Truck = ids[i] };
    }
}
