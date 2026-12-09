// Phase 4: units with waiting triggers decide (AI v3; trucks run the logistics tree).
void DecideTick(Rising DecideNow)
{
    if (Winner >= 0 || Map.N == 0 || Economy.Length < 2) return;
    World w = MakeWorld(Map, Settings, Battle, AllUnits);
    DecidePhase(w);
    foreach (UnitState u in w.U)
    {
        if (!u.Alive || IsPlayerT(u.Type)) continue;
        Entity e = new Entity(u.Id);
        Plan[e] = u.P;
        Mind[e] = MindOf(u);
        Combat[e] = CombatOf(u);
        if (Logi[e] != LogiOf(u)) Logi[e] = LogiOf(u);
    }
    Events = MergeEvents(Events, w.Log);
}
