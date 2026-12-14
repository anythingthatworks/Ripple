// Perception triggers: a unit that spots a new enemy, a unit that comes to see a friendly that sees an enemy (rising edge), and
// a unit whose target is gone, out of sight or (firing) out of range. Then units answer them (DecidePhase).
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
        if (u.P.Target >= 0 && !u.P.Done && u.Type != UnitType.Log) // a truck's target is the squad it delivers to
        {
            if (!w.F[u.Side].Contacts.TryGetValue(u.P.Target, out Contact tc)) PlanOver(w, ref u, "target lost", $"#{u.P.Target} gone");
            else if (u.P.Kind == "fire" && !tc.Seen) PlanOver(w, ref u, "target lost", $"#{u.P.Target} out of sight");
            else if (u.P.Kind == "fire" && Hdist(w.M, u.Tile, tc.Tile) > RangeOf(w, u.Type, u.Tile, tc.Tile)) PlanOver(w, ref u, "out of range", $"#{u.P.Target} at {Hdist(w.M, u.Tile, tc.Tile)} hexes");
        }
    }
    DecidePhase(w);
}
