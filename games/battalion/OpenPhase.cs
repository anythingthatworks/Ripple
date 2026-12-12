// The first tick deploys each side's squads at their posts on the strategy layer (DeployPosts) and its
// starting battalions on the front line (Deploy). There is no economy: nothing is built
// later, and supply is unlimited at each side's entry roads, from where trucks carry it to the battalions.
void OpenPhase(World w, StrategyMap s)
{
    foreach (FacW f in w.F)
    {
        if (f.S.Deployed) continue;
        DeployPosts(w, f.F, s);
        Deploy(w, f.F);
        f.S = f.S with { Deployed = true };
    }
}
