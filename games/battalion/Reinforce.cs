// Every Config.ReinforceSeconds a side gets a battalion (the nth) at one of its supply points, the left one first, then the
// right, and so on. It marches to a barrage point: one in the side's territory against an enemy point that no battalion of
// the side holds or is heading to; of those, the one furthest from the side's squads (a marching squad counts where it is
// going). Its type suits how far the barrage point is from its target: infantry where infantry can reach it, tanks where a
// tank can, artillery further. With no such point left, no battalion comes.
void Reinforce(World w, StrategyMap s, int f, int nth)
{
    HexMap m = w.M;
    int[] entries = OwnEntries(w, f).OrderBy(t => m.Col[t]).ToArray();
    if (entries.Length == 0) return;
    int from = entries[(nth - 1) % entries.Length];
    UnitState[] squads = w.U.Where(u => u.Alive && u.Side == f && u.Type != UnitType.Log && !IsPlayerT(u.Type)).ToArray();
    ImmutableHashSet<int> taken = squads.Select(u => u.P.Post).ToImmutableHashSet();
    int[] at = squads.Select(u => u.P.Dest >= 0 ? u.P.Dest : u.Tile).ToArray();
    StratNode best = null;
    int far = -1;
    foreach (StratNode p in s.Nodes)
    {
        if (p.Kind != "fire" || p.Owner != f || s.Nodes[p.Target].Owner != 1 - f || taken.Contains(p.Id)) continue;
        int d = at.Select(t => Hdist(m, t, p.Tile)).DefaultIfEmpty(int.MaxValue).Min();
        if (d > far) { far = d; best = p; }
    }
    if (best is null) return;
    StratNode target = s.Nodes[best.Target];
    int reach = Hdist(m, best.Tile, target.Tile);
    UnitType type = reach <= Tc(w, UnitType.Inf).Range + w.C.HeightRangeBonus ? UnitType.Inf : reach <= Tc(w, UnitType.Tank).Range + w.C.HeightRangeBonus ? UnitType.Tank : UnitType.Art;
    if (AddBattalion(w, s, type, f, from, best, best.Tile, $"barrage point on the {target.Kind} at {Tn(w, target.Tile)}", target.Tile))
        LogEvent(w, $"{SideName(f)} {type} battalion from {Tn(w, from)} to the barrage point at {Tn(w, best.Tile)}");
}
