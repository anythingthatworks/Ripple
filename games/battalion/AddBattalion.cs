// Asks for a battalion: its squads (TypeCfg.Squads, each a unit on its own hex in formation around anchor, the first leading)
// and one supply truck at truckTile serving it. Dug: it starts dug in.
void AddBattalion(World w, UnitType type, int side, int anchor, int truckTile, bool dug)
{
    TypeCfg tc = Tc(w, type);
    int lead = w.Spawns.Count;
    for (int s = 0; s < Math.Max(1, tc.Squads); s++)
    {
        int t = s == 0 ? anchor : SquadHex(w, type, side, s, anchor);
        if (w.Occ[t] != 0) t = NearestWhere(w, t, 6, x => w.Occ[x] == 0 && SquadOk(w, type, side, x));
        if (w.Occ[t] != 0) continue;
        w.Occ[t] = int.MaxValue; // taken by the new squad
        w.Spawns.Add(new SpawnReq(type, side, t, -1, s == 0 ? -1 : lead, s, dug));
    }
    w.Spawns.Add(new SpawnReq(UnitType.Log, side, truckTile, lead));
}
