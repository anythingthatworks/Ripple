// A side's squads at their posts on the strategy layer (positions standing in its own territory), on the first tick:
//  two infantry squads in every town it holds, in the hexes nearest the enemy;
//  one infantry squad on each assault point;
//  on each barrage point, by how far its point is: close (infantry can reach it) an infantry squad, medium (a tank can) a
//  tank, far an artillery squad. Where the point is the enemy's, the post faces it and a battery shells it (Plan.Aim).
// Squads are grouped into battalions of one type and that type's full size (TypeCfg.Squads), neighbouring posts together,
// each squad whole at one post. A battalion short of posts sets its spare squads beside its first. Each battalion has its
// own truck, which starts on the supply route of its first post's point.
void DeployPosts(World w, int f, StrategyMap s)
{
    HexMap m = w.M;
    float infReach = Tc(w, UnitType.Inf).Range + w.C.HeightRangeBonus, tankReach = Tc(w, UnitType.Tank).Range + w.C.HeightRangeBonus;
    int[] enemy = Enumerable.Range(0, s.Territory.Length).Where(t => s.Territory[t] == 1 - f).ToArray();
    System.Collections.Generic.List<(UnitType Type, int Point, int Tile, string Why, int Aim)> posts = new System.Collections.Generic.List<(UnitType Type, int Point, int Tile, string Why, int Aim)>();
    int Free(UnitType type, int tile, int r) // tile, or the nearest free hex of the side's within r (-1: none)
    {
        bool Ok(int x) => w.Occ[x] == 0 && s.Territory[x] == f && SquadOk(w, type, f, x);
        int at = NearestWhere(w, tile, r, Ok);
        return Ok(at) ? at : -1;
    }
    void Post(int point, UnitType type, int tile, string why, int aim)
    {
        tile = Free(type, tile, 3);
        if (tile < 0) return; // no room
        w.Occ[tile] = int.MaxValue;
        posts.Add((type, point, tile, why, aim));
    }
    foreach (StratNode p in s.Nodes)
    {
        if (p.Owner != f) continue;
        if (p.Kind == "town")
        {
            int[] town = m.Objs[p.Obj].Tiles.Where(t => Passable(w, UnitType.Inf, t)).OrderBy(t => enemy.Select(e => Hdist(m, e, t)).DefaultIfEmpty(0).Min()).ThenBy(t => t).ToArray();
            if (town.Length == 0) continue;
            int second = town.Skip(1).Where(t => Hdist(m, t, town[0]) >= 3).DefaultIfEmpty(town[^1]).First();
            Post(p.Id, UnitType.Inf, town[0], "holding the town", -1);
            Post(p.Id, UnitType.Inf, second, "holding the town", -1);
        }
        else if (p.Kind is "fire" or "assault")
        {
            StratNode at = s.Nodes[p.Target];
            int d = Hdist(m, p.Tile, at.Tile);
            UnitType type = p.Kind == "assault" || d <= infReach ? UnitType.Inf : d <= tankReach ? UnitType.Tank : UnitType.Art;
            Post(p.Target, type, p.Tile, $"{(p.Kind == "fire" ? "barrage" : "assault")} point on the {at.Kind} at {Tn(w, at.Tile)}", at.Owner == 1 - f ? at.Tile : -1);
        }
    }
    int battalions = 0, squads = 0;
    foreach (UnitType type in new UnitType[] { UnitType.Inf, UnitType.Tank, UnitType.Art })
    {
        // from west to east, each battalion takes the first post left and the ones nearest it
        System.Collections.Generic.List<(UnitType Type, int Point, int Tile, string Why, int Aim)> left = posts.Where(p => p.Type == type).OrderBy(p => m.Col[p.Tile]).ThenBy(p => p.Tile).ToList();
        int size = Math.Max(1, Tc(w, type).Squads);
        while (left.Count > 0)
        {
            (UnitType Type, int Point, int Tile, string Why, int Aim) first = left[0];
            System.Collections.Generic.List<(UnitType Type, int Point, int Tile, string Why, int Aim)> bat = left.OrderBy(p => Hdist(m, p.Tile, first.Tile)).ThenBy(p => p.Tile).Take(size).ToList();
            foreach ((UnitType Type, int Point, int Tile, string Why, int Aim) p in bat) left.Remove(p);
            for (int spare = bat.Count; spare < size; spare++)
            {
                int beside = Free(type, first.Tile, 6);
                if (beside < 0) break;
                w.Occ[beside] = int.MaxValue;
                bat.Add(first with { Tile = beside });
            }
            int lead = w.Spawns.Count;
            for (int k = 0; k < bat.Count; k++) w.Spawns.Add(new SpawnReq(type, f, bat[k].Tile, -1, k == 0 ? -1 : lead, k, true, bat[k].Why, bat[k].Aim));
            int[] route = s.Nodes[first.Point].SupplyPath[f].Where(t => s.Territory[t] == f).ToArray(); // from the point to supply
            int truck = NearestWhere(w, route.Length > 0 ? route[Math.Min(8, route.Length - 1)] : first.Tile, 6, x => w.Occ[x] == 0 && Passable(w, UnitType.Log, x));
            w.Occ[truck] = int.MaxValue;
            w.Spawns.Add(new SpawnReq(UnitType.Log, f, truck, lead));
            battalions++;
            squads += bat.Count;
        }
    }
    LogEvent(w, $"{SideName(f)} posts {squads} squads in {battalions} battalions around its points");
}
