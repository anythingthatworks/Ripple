// Phase 8: captures, the winner, and finished plans.
void CaptureTick(bool CaptureNow)
{
    if (!CaptureNow || Winner >= 0 || Map.N == 0 || Economy.Length < 2) return;
    var w = MakeWorld(Map, Settings, Battle, AllUnits);
    CapturePhase(w);
    foreach (var u in w.U)
    {
        if (!u.Alive || IsPlayerT(u.Type)) continue;
        var e = new Entity(u.Id);
        Plan[e] = u.P;
        Mind[e] = MindOf(u);
    }
    Owner = Keep(Owner, w.Owner);
    CapF = Keep(CapF, w.CapF);
    CapT = Keep(CapT, w.CapT);
    Winner = w.Winner;
    Economy = [w.F[0].E, w.F[1].E];
    Events = MergeEvents(Events, w.Log);
}
