// A side's battalions at their posts on the strategy layer, on the first tick: one whole battalion to a node, its lead squad
// on the node and the others in formation beside it (SquadHex), with its own truck on the supply route of the node's point.
//  Every town the side holds: infantry, at the edge nearest the enemy.
//  Every position in its own territory against an enemy point (those aimed at its own points stay empty): infantry on an
//  assault point; on a barrage point, by how far its point is: close (infantry can reach it) infantry, medium (a tank can)
//  tanks, far artillery. The battalion faces the point, and artillery shells it (Plan.Aim).
void DeployPosts(World w, int f, StrategyMap s)
{
    HexMap m = w.M;
    float infReach = Tc(w, UnitType.Inf).Range + w.C.HeightRangeBonus, tankReach = Tc(w, UnitType.Tank).Range + w.C.HeightRangeBonus;
    int[] enemy = Enumerable.Range(0, s.Territory.Length).Where(t => s.Territory[t] == 1 - f).ToArray();
    System.Collections.Generic.List<(UnitType Type, int Point, int Tile, string Why, int Aim)> posts = new System.Collections.Generic.List<(UnitType Type, int Point, int Tile, string Why, int Aim)>();
    int Take(UnitType type, int tile, int r) // takes tile, or the nearest free hex of the side's within r (-1: none)
    {
        bool Ok(int x) => w.Occ[x] == 0 && s.Territory[x] == f && SquadOk(w, type, f, x);
        int at = NearestWhere(w, tile, r, Ok);
        if (!Ok(at)) return -1;
        w.Occ[at] = int.MaxValue;
        return at;
    }
    void Post(int point, UnitType type, int tile, string why, int aim)
    {
        int at = Take(type, tile, 3);
        if (at >= 0) posts.Add((type, point, at, why, aim));
    }
    // the lead squads first, so each gets its node before other battalions' squads stand around theirs
    foreach (StratNode p in s.Nodes)
    {
        if (p.Owner != f) continue;
        if (p.Kind == "town")
        {
            int[] town = m.Objs[p.Obj].Tiles.Where(t => Passable(w, UnitType.Inf, t)).OrderBy(t => enemy.Select(e => Hdist(m, e, t)).DefaultIfEmpty(0).Min()).ThenBy(t => t).ToArray();
            if (town.Length > 0) Post(p.Id, UnitType.Inf, town[0], "holding the town", -1);
        }
        else if (p.Kind is "fire" or "assault")
        {
            StratNode at = s.Nodes[p.Target];
            if (at.Owner != 1 - f) continue;
            int d = Hdist(m, p.Tile, at.Tile);
            UnitType type = p.Kind == "assault" || d <= infReach ? UnitType.Inf : d <= tankReach ? UnitType.Tank : UnitType.Art;
            Post(p.Target, type, p.Tile, $"{(p.Kind == "fire" ? "barrage" : "assault")} point on the {at.Kind} at {Tn(w, at.Tile)}", at.Tile);
        }
    }
    foreach ((UnitType type, int point, int tile, string why, int aim) in posts)
    {
        int lead = w.Spawns.Count;
        w.Spawns.Add(new SpawnReq(type, f, tile, -1, -1, 0, true, why, aim));
        for (int k = 1; k < Tc(w, type).Squads; k++)
        {
            int at = Take(type, SquadHex(w, type, f, k, tile), 4);
            if (at >= 0) w.Spawns.Add(new SpawnReq(type, f, at, -1, lead, k, true, why, aim));
        }
        int[] route = s.Nodes[point].SupplyPath[f].Where(t => s.Territory[t] == f).ToArray(); // from the point to supply
        int truck = NearestWhere(w, route.Length > 0 ? route[Math.Min(8, route.Length - 1)] : tile, 6, x => w.Occ[x] == 0 && Passable(w, UnitType.Log, x));
        w.Occ[truck] = int.MaxValue;
        w.Spawns.Add(new SpawnReq(UnitType.Log, f, truck, lead));
    }
    LogEvent(w, $"{SideName(f)} posts {string.Join(", ", posts.GroupBy(p => p.Type).OrderBy(g => g.Key).Select(g => $"{g.Count()} {g.Key}"))} battalions, one to a node");
}
