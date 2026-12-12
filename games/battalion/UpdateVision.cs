// Every unit sees the hexes in its sight radius it has line of sight to; a side knows an enemy unit when any of its units can
// spot it (concealed units only up close). Contacts no longer seen are remembered for Memory seconds, and dropped once their
// last-known hex has been in view for GhostGrace seconds with nothing there. While squads
// hold and nothing burns (Config.SquadsHold, NoDamage), a squad standing still keeps the hexes it saw: working them out is costly.
void UpdateVision(World w)
{
    Config c = w.C;
    foreach (FacW f in w.F) Array.Clear(f.VisCnt);
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive) { u.Vis = ImmutableArray<int>.Empty; u.Spot = ImmutableArray<int>.Empty; continue; }
        if (c.SquadsHold && c.NoDamage && !u.Moving && u.StillT > 0 && u.Vis.Length > 0 && u.Type != UnitType.Log && !IsPlayerT(u.Type))
        {
            foreach (int t in u.Vis) w.F[u.Side].VisCnt[t]++;
            continue;
        }
        ImmutableArray<int>.Builder vis = ImmutableArray.CreateBuilder<int>();
        foreach (int t in VisibleFrom(w, u.Tile, c.Vision)) { w.F[u.Side].VisCnt[t]++; vis.Add(t); }
        u.Vis = vis.ToImmutable();
    }
    foreach (FacW f in w.F)
        foreach (int id in f.Contacts.Keys.ToArray()) f.Contacts[id] = f.Contacts[id] with { Seen = false };
    ImmutableArray<int>.Builder[] spots = new ImmutableArray<int>.Builder[w.U.Length];
    for (int i = 0; i < w.U.Length; i++) spots[i] = ImmutableArray.CreateBuilder<int>();
    for (int j = 0; j < w.U.Length; j++)
    {
        UnitState e = w.U[j];
        if (!e.Alive) continue;
        FacW f = w.F[1 - e.Side];
        if (f.VisCnt[e.Tile] == 0) continue;
        ImmutableArray<int>.Builder src = ImmutableArray.CreateBuilder<int>();
        for (int i = 0; i < w.U.Length; i++)
        {
            UnitState u = w.U[i];
            if (!u.Alive || u.Side == e.Side) continue;
            if (u.Type == UnitType.Log && e.Type == UnitType.Player) continue; // trucks cannot see players (the testbed's raiders)
            if (!CanSpot(w, u, e)) continue;
            src.Add(u.Id);
            spots[i].Add(e.Id);
        }
        if (src.Count == 0) continue;
        Upsert(w, f, e, true, src.ToImmutable(), e.Tile, false, 0);
        foreach (int id in src) Un(w, id).LastContactT = w.T;
    }
    for (int i = 0; i < w.U.Length; i++) if (w.U[i].Alive) w.U[i].Spot = spots[i].ToImmutable();
    foreach (FacW f in w.F)
        foreach (int id in f.Contacts.Keys.ToArray())
        {
            Contact k = f.Contacts[id];
            if (k.Seen) continue;
            if (Ago(w, k.T) > c.Memory) { f.Contacts.Remove(id); continue; }
            if (f.VisCnt[k.Tile] > 0)
            {
                float iv = k.InViewT + c.TickDt * c.Pace;
                if (iv >= c.GhostGrace) f.Contacts.Remove(id); else f.Contacts[id] = k with { InViewT = iv };
            }
            else if (k.InViewT != 0) f.Contacts[id] = k with { InViewT = 0 };
        }
}
