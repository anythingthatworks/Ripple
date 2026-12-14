// A battalion that lost its supply truck gets a new one, full, at the side's nearest supply point.
void ReplaceTrucks(World w, int f)
{
    foreach (UnitState u in w.U)
    {
        if (!u.Alive || u.Side != f || u.Lead != u.Id || u.Type == UnitType.Log || HasUnit(w, u.Truck)) continue;
        int from = NearestEntry(w, f, u.Tile);
        int at = from < 0 ? -1 : NearestWhere(w, from, 8, x => w.Occ[x] == 0 && Passable(w, UnitType.Log, x));
        if (at < 0) continue;
        w.Occ[at] = int.MaxValue;
        w.Spawns.Add(new SpawnReq(UnitType.Log, f, at, -1, Call: u.Call.TrimEnd('A', 'B', 'C', 'D'), ForUnit: u.Id));
    }
}
