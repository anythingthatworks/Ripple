// In the mission, the first tick sets out Red's defences (MissionDeploy) and that is all. Otherwise the first tick deploys each side's starting battalions (Deploy); then every Config.ReinforceSeconds each side gets another
// (Reinforce; before: the battle time a tick ago) and trucks for those that lost theirs. Supply is unlimited at each side's entry roads, from where trucks carry
// it to the battalions.
void OpenPhase(World w, StrategyMap s, float before, Mission layout)
{
    if (w.C.Mission)
    {
        // the mission: Red's defences, once (again if a new battle began in the same instant and took them away)
        if (!w.F[1].S.Deployed || (w.T < 3 && !w.U.Any(u => u.Alive && u.Side == 1))) MissionDeploy(w, layout);
        foreach (FacW f in w.F) f.S = f.S with { Deployed = true };
        return;
    }
    int nth = (int)(w.T / w.C.ReinforceSeconds);
    bool due = nth > (int)(before / w.C.ReinforceSeconds);
    foreach (FacW f in w.F)
    {
        if (!f.S.Deployed)
        {
            Deploy(w, s, f.F);
            f.S = f.S with { Deployed = true };
        }
        else if (due)
        {
            ReplaceTrucks(w, f.F);
            Reinforce(w, s, f.F, nth);
        }
    }
}
