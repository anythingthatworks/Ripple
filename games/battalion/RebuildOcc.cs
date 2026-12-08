// Who stands where: OccMask has bit f set where side f has a combat unit (OccMaskL leaves players out, for trucks); Occ is one
// representative unit per hex, a stationary one when there is one.
void RebuildOcc(World w)
{
    Array.Clear(w.Occ);
    Array.Clear(w.OccMask);
    Array.Clear(w.OccMaskL);
    foreach (UnitState u in w.U)
    {
        if (!u.Alive || u.Type == UnitType.Log) continue;
        w.OccMask[u.Tile] |= (byte)(1 << u.Side);
        if (u.Type != UnitType.Player) w.OccMaskL[u.Tile] |= (byte)(1 << u.Side);
        int o = w.Occ[u.Tile];
        if (o == 0 || (w.U[w.Ix[o]].Moving && !u.Moving)) w.Occ[u.Tile] = u.Id;
    }
}
