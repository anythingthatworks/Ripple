// Every unit sees the hexes in its sight radius it has line of sight to; a side knows an enemy unit when any of its units can
// spot it (concealed units only up close). Contacts no longer seen are remembered for Memory seconds, and dropped once their
// last-known hex has been in view for GhostGrace seconds with nothing there.
void UpdateVision(World w)
{
    var c = w.C;
    foreach (var f in w.F) Array.Clear(f.VisCnt);
    for (var i = 0; i < w.U.Length; i++)
    {
        ref var u = ref w.U[i];
        if (!u.Alive) { u.Vis = ImmutableArray<int>.Empty; u.Spot = ImmutableArray<int>.Empty; continue; }
        var vis = ImmutableArray.CreateBuilder<int>();
        foreach (var t in InRadius(w.M, u.Tile, c.Vision))
            if (SeeLine(w, u.Tile, t)) { w.F[u.Side].VisCnt[t]++; vis.Add(t); }
        u.Vis = vis.ToImmutable();
    }
    foreach (var f in w.F)
        foreach (var id in f.Contacts.Keys.ToArray()) f.Contacts[id] = f.Contacts[id] with { Seen = false };
    var spots = new ImmutableArray<int>.Builder[w.U.Length];
    for (var i = 0; i < w.U.Length; i++) spots[i] = ImmutableArray.CreateBuilder<int>();
    for (var j = 0; j < w.U.Length; j++)
    {
        var e = w.U[j];
        if (!e.Alive) continue;
        var f = w.F[1 - e.Side];
        if (f.VisCnt[e.Tile] == 0) continue;
        var src = ImmutableArray.CreateBuilder<int>();
        for (var i = 0; i < w.U.Length; i++)
        {
            var u = w.U[i];
            if (!u.Alive || u.Side == e.Side) continue;
            if (u.Type == UnitType.Log && e.Type == UnitType.Player) continue; // trucks cannot see players (the testbed's raiders)
            if (!CanSpot(w, u, e)) continue;
            src.Add(u.Id);
            spots[i].Add(e.Id);
        }
        if (src.Count == 0) continue;
        Upsert(w, f, e, true, src.ToImmutable(), e.Tile, false, 0);
        foreach (var id in src) Un(w, id).LastContactT = w.T;
    }
    for (var i = 0; i < w.U.Length; i++) if (w.U[i].Alive) w.U[i].Spot = spots[i].ToImmutable();
    foreach (var f in w.F)
        foreach (var id in f.Contacts.Keys.ToArray())
        {
            var k = f.Contacts[id];
            if (k.Seen) continue;
            if (Ago(w, k.T) > c.Memory) { f.Contacts.Remove(id); continue; }
            if (f.VisCnt[k.Tile] > 0)
            {
                var iv = k.InViewT + c.TickDt * c.Pace;
                if (iv >= c.GhostGrace) f.Contacts.Remove(id); else f.Contacts[id] = k with { InViewT = iv };
            }
            else if (k.InViewT != 0) f.Contacts[id] = k with { InViewT = 0 };
        }
}
