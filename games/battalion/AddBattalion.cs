// Asks for a battalion to hold strategy node post: its squads (TypeCfg.Squads, each a unit on its own hex, the first leading)
// in formation around hex at, and its own supply truck. Standing at its post already (at is dest), it starts dug in; else
// each squad marches to its own hex of the formation around dest. Aim: see PlanState. False when there is no room at at.
bool AddBattalion(World w, StrategyMap s, UnitType type, int f, int at, StratNode post, int dest, string why, int aim)
{
    bool there = at == dest;
    int Take(int tile, int r) // takes tile, or the nearest hex of the side's within r that is free and nobody's destination (-1: none)
    {
        bool Ok(int x) => w.Occ[x] == 0 && s.Territory[x] == f && SquadOk(w, type, f, x) && !w.U.Any(u => u.Alive && u.Type != UnitType.Log && u.P.Dest == x);
        int hex = NearestWhere(w, tile, r, Ok);
        if (!Ok(hex)) return -1;
        w.Occ[hex] = int.MaxValue;
        return hex;
    }
    int lead = w.Spawns.Count, leadTile = -1, leadDest = -1;
    for (int k = 0; k < Math.Max(1, Tc(w, type).Squads); k++)
    {
        int tile = Take(k == 0 ? at : SquadHex(w, type, f, k, leadTile), 8);
        if (tile < 0) { if (k == 0) return false; continue; }
        int goal = there ? tile : Take(k == 0 ? dest : SquadHex(w, type, f, k, leadDest), 4);
        if (goal < 0) { if (k == 0) return false; continue; }
        if (k == 0) (leadTile, leadDest) = (tile, goal);
        PlanState orders = new PlanState { Kind = "hold", Node = "post", Post = post.Id, Dest = goal, Aim = aim, T = w.T, Why = why };
        w.Spawns.Add(new SpawnReq(type, f, tile, -1, k == 0 ? -1 : lead, k, there, orders));
    }
    int truck = NearestWhere(w, at, 8, x => w.Occ[x] == 0 && Passable(w, UnitType.Log, x) && s.Territory[x] == f);
    w.Occ[truck] = int.MaxValue;
    w.Spawns.Add(new SpawnReq(UnitType.Log, f, truck, lead));
    return true;
}
