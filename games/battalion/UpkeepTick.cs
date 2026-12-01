// Phase 7: cooldowns, suppression, recovery, supply, digging in, trucks loading and delivering; downed players come back.
void UpkeepTick(bool UpkeepNow)
{
    if (!UpkeepNow || Winner >= 0 || Map.N == 0 || Economy.Length < 2) return;
    var w = MakeWorld(Map, Settings, Battle, AllUnits);
    UpkeepPhase(w);
    foreach (var u in w.U)
    {
        var e = new Entity(u.Id);
        if (!u.Alive && !IsPlayerT(u.Type))
        {
            Destroy(e);
            foreach (var (b, info) in Body) if (info.Platoon == u.Id) Destroy(b);
            continue;
        }
        Strength[e] = u.Strength;
        Supply[e] = u.Supply;
        Combat[e] = CombatOf(u);
        Logi[e] = LogiOf(u);
        Wounds[e] = WoundsOf(u);
    }
    Economy = [w.F[0].E, w.F[1].E];
    Trench = Keep(Trench, w.Trench);
    Events = MergeEvents(Events, w.Log);
}
