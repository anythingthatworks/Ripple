// The mission's opening: Red's defenders in their trenches at every post of the mission (Mission.Posts), each squad on its own, holding its hex. Nobody else comes.
void MissionDeploy(World w, Mission plan)
{
    string[] lines = ["outpost", "outer line", "inner line", "gun"];
    for (int k = 0; k < plan.Posts.Length; k++)
    {
        int t = plan.Posts[k];
        PlanState orders = new PlanState { Kind = "hold", Node = "post", Dest = t, T = w.T, Why = $"holding the {lines[plan.Line[k]]}" };
        w.Spawns.Add(new SpawnReq(UnitType.Inf, 1, t, -1, -1, 0, true, orders, $"{plan.Line[k] + 1}{(char)('A' + k % 26)}"));
    }
    LogEvent(w, $"The great gun at {Tn(w, plan.Gun)} is held by {plan.Posts.Length} squads");
}
