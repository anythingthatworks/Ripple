// Phase 2, every other tick: both sides' threat maps.
void ThreatTick(bool ThreatNow)
{
    if (!ThreatNow || Winner >= 0 || Map.N == 0 || Tick % 2 != 0) return;
    var w = MakeWorld(Map, Settings, Battle, AllUnits);
    UpdateThreat(w, 0);
    UpdateThreat(w, 1);
    Threat = [new ThreatMap([.. w.F[0].Th], [.. w.F[0].ThLog], [.. w.F[0].Fr], [.. w.F[0].En]), new ThreatMap([.. w.F[1].Th], [.. w.F[1].ThLog], [.. w.F[1].Fr], [.. w.F[1].En])];
}
