// Per-tick perception triggers: a unit that spots a new enemy, and a unit that comes to see a friendly that sees an enemy (rising edge).
void Perceive(World w)
{
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive) continue;
        ImmutableArray<int> prev = u.SpotPrev;
        foreach (int id in u.Spot) if (!prev.Contains(id)) Trigger(w, ref u, "sees new enemy", $"#{id}");
        u.SpotPrev = u.Spot;
        int via = 0;
        foreach (UnitState v in w.U)
        {
            if (!v.Alive || v.Side != u.Side || v.Id == u.Id || v.Spot.Length == 0) continue;
            if (u.Type == UnitType.Log && !v.Spot.Any(id => HasUnit(w, id) && Un(w, id).Type != UnitType.Player)) continue;
            if (Hdist(w.M, u.Tile, v.Tile) <= w.C.Vision && SeeLine(w, u.Tile, v.Tile)) { via = v.Id; break; }
        }
        if (via > 0 && !u.SawSpotter) Trigger(w, ref u, "sees friendly that sees enemy", $"#{via}");
        u.SawSpotter = via > 0;
    }
}
