// The first tick deploys each side's starting battalions on the front line (Deploy). There is no economy: nothing is built
// later, and supply is unlimited at each side's entry roads, from where trucks carry it to the battalions.
void OpenPhase(World w)
{
    foreach (FacW f in w.F)
    {
        if (f.S.Deployed) continue;
        Deploy(w, f.F);
        f.S = f.S with { Deployed = true };
    }
}
