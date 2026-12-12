// Phase 8: captures, the winner, and the plans that ended with them. After a win, the battlefield waits 30 s and then a new battle starts
// on the next map seed.
void CaptureTick(Rising CaptureNow)
{
    if (Map.N == 0 || Sides.Length < 2 || AiPaused || Settings.SquadsHold) return;
    if (Winner >= 0)
    {
        WonFor += Settings.TickDt;
        if (WonFor >= 30) MapSeed = MapSeed + 1;
        return;
    }
    World w = MakeWorld(Map, Settings, Battle, AllUnits);
    CapturePhase(w);
    foreach (UnitState u in w.U)
    {
        if (!u.Alive || IsPlayerT(u.Type)) continue;
        Entity e = new Entity(u.Id);
        Plan[e] = u.P;
        Mind[e] = MindOf(u);
        Combat[e] = CombatOf(u);
        if (Logi[e] != LogiOf(u)) Logi[e] = LogiOf(u);
    }
    Owner = Keep(Owner, w.Owner);
    CapF = Keep(CapF, w.CapF);
    CapT = Keep(CapT, w.CapT);
    Winner = w.Winner;
    Sides = [w.F[0].S, w.F[1].S];
    Events = MergeEvents(Events, w.Log);
}
