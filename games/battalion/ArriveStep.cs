void ArriveStep(World w, ref UnitState u)
{
    int nx = u.NextTile;
    if (u.Type != UnitType.Log)
    {
        if (w.Occ[u.Tile] == u.Id) w.Occ[u.Tile] = 0;
        if (w.Occ[nx] == 0) w.Occ[nx] = u.Id;
        w.OccMask[nx] |= (byte)(1 << u.Side);
        u.Supply = Math.Max(0, u.Supply - Tc(w, u.Type).MoveCost);
    }
    u.Tile = nx;
    u.Revealed = false;
    if (u.HasPath && u.Path.Length > 0 && u.Path[0] == nx) u.Path = u.Path.RemoveAt(0);
    u.Prog = 0;
    u.NextTile = -1;
    u.BlockedT = 0;
    u.Sidestep = false;
}
