// The mission's opening: Red's defenders in their trenches at every post of the mission (Mission.Posts), each squad on its own, holding its hex, and three
// Gepards (anti-aircraft tanks, alone) just behind the lines (AirWar shoots at the gunship with them). Nobody else comes.
void MissionDeploy(World w, Mission plan)
{
    string[] lines = ["outpost", "outer line", "inner line", "gun"];
    for (int k = 0; k < plan.Posts.Length; k++)
    {
        int t = plan.Posts[k];
        PlanState orders = new PlanState { Kind = "hold", Node = "post", Dest = t, T = w.T, Why = $"holding the {lines[plan.Line[k]]}" };
        w.Spawns.Add(new SpawnReq(UnitType.Inf, 1, t, -1, -1, 0, true, orders, $"{plan.Line[k] + 1}{(char)('A' + k % 26)}"));
    }
    // three Gepards (single tanks): behind the outer line's flanks and the middle of the inner line, so the airspace over the approach is covered
    int[] outer = Enumerable.Range(0, plan.Posts.Length).Where(k => plan.Line[k] == 1).ToArray();
    int[] inner = Enumerable.Range(0, plan.Posts.Length).Where(k => plan.Line[k] == 2).ToArray();
    int[] aa = [outer.Length > 1 ? outer[1] : -1, outer.Length > 5 ? outer[^2] : -1, inner.Length > 0 ? inner[inner.Length / 2] : -1];
    foreach (int k in aa.Where(k => k >= 0))
    {
        int post = plan.Posts[k];
        int t = w.M.Nb[post].Where(n => !w.M.River[n] && !w.M.Lake[n] && !plan.Posts.Contains(n)).DefaultIfEmpty(post).MinBy(n => Hdist(w.M, n, plan.Gun));
        PlanState orders = new PlanState { Kind = "hold", Node = "post", Dest = t, T = w.T, Why = "covering the sky" };
        w.Spawns.Add(new SpawnReq(UnitType.Tank, 1, t, -1, -1, 0, true, orders, $"AA{k}"));
    }
    // two patrols of two squads, one on each flank: the lead squad walks the beat, the other keeps with it (Lead)
    for (int which = 0; which < 2; which++)
    {
        int[] route = PatrolRoute(w.M, w.C.HexMeters, plan, which);
        if (route.Length == 0) continue;
        string name = which == 0 ? "A" : "B";
        int lead = w.Spawns.Count;
        PlanState walk = new PlanState { Kind = "patrol", Node = "post", Dest = route[0], Aim = route[1 % route.Length], Step = 0, Until = -1, T = w.T, Why = "on patrol" };
        w.Spawns.Add(new SpawnReq(UnitType.Inf, 1, route[0], -1, -1, 0, false, walk, $"P{name}1"));
        int start = w.M.Nb[route[0]].Where(n => !w.M.River[n] && !w.M.Lake[n]).DefaultIfEmpty(route[0]).First();
        w.Spawns.Add(new SpawnReq(UnitType.Inf, 1, start, -1, lead, 1, false, new PlanState { Kind = "patrol", Node = "post", Dest = start, T = w.T, Why = "on patrol with its lead squad" }, $"P{name}2"));
    }
    LogEvent(w, $"The great gun at {Tn(w, plan.Gun)} is held by {plan.Posts.Length} squads");
}
