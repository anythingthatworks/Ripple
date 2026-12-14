// Phase 2, every other tick: a side's threat map, the two in turn (not while nothing hurts: Config.NoDamage).
void ThreatTick(Rising ThreatNow)
{
    if (Winner >= 0 || Map.N == 0 || Tick % 2 != 0 || AiPaused || Settings.NoDamage) return;
    World w = MakeWorld(Map, Settings, Battle, AllUnits);
    int f = (int)(Tick / 2 % 2);
    UpdateThreat(w, f);
    ThreatMap now = new ThreatMap([.. w.F[f].Th], [.. w.F[f].ThLog], [.. w.F[f].Fr], [.. w.F[f].En]);
    Threat = f == 0 ? [now, Threat[1]] : [Threat[0], now];
}
