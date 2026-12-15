// Phase 7: cooldowns, suppression, recovery, supply, digging in, trucks loading and delivering; downed players come back.
void UpkeepTick(Rising UpkeepNow)
{
    if (Winner >= 0 || Map.N == 0 || Sides.Length < 2 || AiPaused) return;
    bool lost = false;
    foreach ((Entity _, Arsenal a) in Munitions) if (a.Hp <= 0) lost = true;
    World w = MakeWorld(Map, Settings, Battle, AllUnits) with { HoldDead = Settings.Mission && lost }; // in the mission the dead come back aboard the gunship
    UpkeepPhase(w);
    // what a unit recovered goes to its wounded (or damaged) bodies
    System.Collections.Generic.Dictionary<int, int> living = new System.Collections.Generic.Dictionary<int, int>();
    if (w.U.Any(u => u.Alive && u.Recovering))
    {
        foreach ((Entity _, BodyInfo info) in Body) if (info.Hp < 100) living[info.Platoon] = (living.TryGetValue(info.Platoon, out int had) ? had : 0) + 1;
        foreach ((Entity b, BodyInfo info) in Body)
        {
            if (info.Hp >= 100 || !HasUnit(w, info.Platoon) || !Un(w, info.Platoon).Recovering) continue;
            UnitState u = Un(w, info.Platoon);
            Body[b] = info with { Hp = Math.Min(100, info.Hp + (u.Strength - Strength[new Entity(u.Id)]) * w.C.Types[(int)u.Type].Bodies / living[info.Platoon]) };
        }
    }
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
        if (Motion[e].StillT != u.StillT) Motion[e] = Motion[e] with { StillT = u.StillT };
        Wounds[e] = WoundsOf(u);
        if (IsPlayerT(u.Type)) continue;
        Plan[e] = u.P;
        Mind[e] = MindOf(u);
    }
    Sides = [w.F[0].S, w.F[1].S];
    Trench = Keep(Trench, w.Trench);
    Events = MergeEvents(Events, w.Log);
}
