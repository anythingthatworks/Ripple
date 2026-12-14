// The squads of a battalion other than its lead squad (infantry and tanks; guns keep their place beside the lead). While the
// lead marches they march with it, each to its own place around where it is going. Once it stands, each looks every few
// seconds for the best place near it to fight from (SupportHex) and moves there.
void SupportPhase(World w)
{
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive || u.Type is not (UnitType.Inf or UnitType.Tank) || u.Lead < 0 || u.Lead == u.Id || !HasUnit(w, u.Lead) || u.Ride >= 0) continue;
        if (u.P.Node is not ("post" or "approach")) continue;
        UnitState l = Un(w, u.Lead);
        if (l.P.Dest >= 0 && l.Tile != l.P.Dest)
        {
            if (u.P.Dest < 0 || Hdist(w.M, u.P.Dest, l.P.Dest) > 5) u.P = u.P with { Dest = SquadHex(w, u.Type, u.Side, u.Slot, l.P.Dest), Done = false };
            continue;
        }
        bool away = Hdist(w.M, u.Tile, l.Tile) > 5;
        if (IsMid(u) || (u.Tile != u.P.Dest && u.HasPath && !away) || Ago(w, u.LastDecideT) < 3) continue;
        u.LastDecideT = w.T;
        (int hex, string why) = SupportHex(w, u, l);
        if (hex == u.P.Dest) continue;
        u.P = u.P with { Dest = hex, Done = false, Why = $"{why}, near the lead squad {l.Call}" };
    }
}
