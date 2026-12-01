// Phase 4: units with waiting triggers decide (AI v3; trucks run the logistics tree).
void DecideTick(bool DecideNow)
{
    if (!DecideNow || Winner >= 0 || Map.N == 0 || Economy.Length < 2) return;
    var w = MakeWorld(Map, Settings, Battle, AllUnits);
    DecidePhase(w);
    foreach (var u in w.U)
    {
        if (!u.Alive || IsPlayerT(u.Type)) continue;
        var e = new Entity(u.Id);
        Plan[e] = u.P;
        Mind[e] = MindOf(u);
        Combat[e] = CombatOf(u);
    }
    Events = MergeEvents(Events, w.Log);
}
