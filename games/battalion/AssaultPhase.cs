// Platoons of assaulters, every tick. They march to their assault point (plan node "approach"), wait there for the squads
// behind (12 s of battle at most) and until the odds are good enough (StormOdds; even will do after StormWait), then storm the place (node "storm"), in bounds (HoldsForBound): each squad goes for the nearest hex of it the side
// does not hold that no other squad of the platoon is after (next to it, when an enemy stands there) until all of it is
// taken. Then, or when the place falls before they get there, they go for the next (PickAssault); with none, they stay.
void AssaultPhase(World w, StrategyMap s)
{
    HexMap m = w.M;
    for (int i = 0; i < w.U.Length; i++)
    {
        UnitState l = w.U[i];
        if (!l.Alive || !l.Assaulter || l.Lead != l.Id || l.P.Post < 0 || l.P.Post >= s.Nodes.Length) continue;
        int[] squads = Enumerable.Range(0, w.U.Length).Where(j => w.U[j].Alive && w.U[j].Lead == l.Id && w.U[j].Type != UnitType.Log).ToArray();
        StratNode post = s.Nodes[l.P.Post];
        Objective place = post.Kind == "assault" ? m.Objs[s.Nodes[post.Target].Obj] : null;
        if (place is null || ObjControl(w, l.Side, place) == "ours")
        {
            if (l.P.Node == "post" && Ago(w, l.LastDecideT) < 10) continue; // nothing to storm: look again now and then
            (StratNode next, float odds) = PickAssault(w, s, l.Side, l.Tile, l.Id);
            foreach (int j in squads)
            {
                ref UnitState u = ref w.U[j];
                u.LastDecideT = w.T;
                u.P = next is null
                    ? new PlanState { Kind = "hold", Node = "post", Post = l.P.Post, Dest = u.Tile, T = w.T, Why = "nothing left to storm" }
                    : new PlanState { Kind = "hold", Node = "approach", Post = next.Id, Dest = SquadHex(w, u.Type, u.Side, u.Slot, next.Tile), Safe = true, T = w.T, Why = $"to storm the {s.Nodes[next.Target].Kind} at {Tn(w, s.Nodes[next.Target].Tile)}, {Odds(odds)} to 1" };
            }
            if (next is not null) LogEvent(w, $"{SideName(l.Side)} assaulters {l.Call} go on to storm the {s.Nodes[next.Target].Kind} at {Tn(w, s.Nodes[next.Target].Tile)} ({Odds(odds)} to 1)");
            continue;
        }
        if (l.P.Node == "approach")
        {
            if (l.Tile != l.P.Dest && Hdist(m, l.Tile, post.Tile) > 2) continue;
            bool gathered = squads.All(j => Hdist(m, w.U[j].Tile, l.Tile) <= 4);
            if (!gathered && l.StillT < 12) continue;
            // they go in only with the odds on their side: those who can fire on the place from where they are, and the other assaulters already here
            float own = squads.Sum(j => Pow(w, w.U[j].Type) * w.U[j].Strength / 100);
            float now = AssaultOdds(w, s, l.Side, post.Target, l.Id, own, true);
            if (now < w.C.StormOdds && !(now >= 1 && l.StillT > w.C.StormWait)) continue;
            LogEvent(w, $"{SideName(l.Side)} assaulters {l.Call} storm the {s.Nodes[post.Target].Kind} at {Tn(w, place.Center)} ({Odds(now)} to 1)");
        }
        // storming: a hex of the place for every squad
        System.Collections.Generic.HashSet<int> after = new System.Collections.Generic.HashSet<int>();
        bool Enemy(int x) => (w.OccMask[x] & (1 << (1 - l.Side))) != 0;
        foreach (int j in squads)
        {
            UnitState u = w.U[j];
            if (u.P.Node == "storm" && u.P.Dest >= 0 && w.Owner[u.P.Dest] != u.Side && u.P.StopAdj == Enemy(u.P.Dest) && !u.PathFail) after.Add(u.P.Dest);
        }
        foreach (int j in squads)
        {
            ref UnitState u = ref w.U[j];
            int at = u.Tile, had = u.P.Dest, side = u.Side;
            if (u.P.Node == "storm" && had >= 0 && w.Owner[had] != side && u.P.StopAdj == Enemy(had) && !u.PathFail) continue;
            if (u.PathFail && u.RepathT > 0 && u.P.Node == "storm") continue;
            int[] left = place.Tiles.Where(x => w.Owner[x] != side && !after.Contains(x) && Passable(w, UnitType.Inf, x)).ToArray();
            if (left.Length == 0) left = place.Tiles.Where(x => w.Owner[x] != side).ToArray();
            if (left.Length == 0) continue;
            int go = left.MinBy(x => Hdist(m, at, x) * 1000 + x);
            after.Add(go);
            u.P = new PlanState { Kind = "assault", Node = "storm", Post = l.P.Post, Dest = go, StopAdj = Enemy(go), T = w.T, Why = $"storming the {s.Nodes[post.Target].Kind} at {Tn(w, go)}" };
        }
    }
}
