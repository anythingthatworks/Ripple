// Phase 7: cooldowns, suppression, recovery, supply, digging in, trucks loading and delivering; downed players come back.
void UpkeepTick(Rising UpkeepNow)
{
    if (Winner >= 0 || Map.N == 0 || Sides.Length < 2 || AiPaused) return;
    World w = MakeWorld(Map, Settings, Battle, AllUnits);
    UpkeepPhase(w);
    foreach (UnitState u in w.U)
    {
        Entity e = new Entity(u.Id);
        if (!u.Alive && !IsPlayerT(u.Type))
        {
            Destroy(e);
            foreach ((Entity b, BodyInfo info) in Body) if (info.Platoon == u.Id) Destroy(b);
            continue;
        }
        Strength[e] = u.Strength;
        Supply[e] = u.Supply;
        Combat[e] = CombatOf(u);
        Logi[e] = LogiOf(u);
        Wounds[e] = WoundsOf(u);
        if (IsPlayerT(u.Type)) continue;
        Plan[e] = u.P;
        Mind[e] = MindOf(u);
    }
    Sides = [w.F[0].S, w.F[1].S];
    Trench = Keep(Trench, w.Trench);
    Events = MergeEvents(Events, w.Log);
}
