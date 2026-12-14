// Every Config.ReinforceSeconds a side gets a battalion (the nth) at one of its supply points, the left one first, then the
// right, and so on: two for the barrage points, then two of assaulters, in turn (either when there is nothing for the
// other); none while it has MaxBattalions.
//  A barrage battalion marches to a barrage point: one in the side's territory against an enemy point that no battalion of
//  the side holds or is heading to; of those, the one furthest from the side's squads (a marching squad counts where it is
//  going). Its type suits how far the barrage point is from its target: infantry where infantry can reach it, tanks where a
//  tank can (a battery every other time, when it is not too near), artillery further.
//  Assaulters march to the assault point where the side is most superior (PickAssault; none when outnumbered two to one everywhere), and storm the place from there.
void Reinforce(World w, StrategyMap s, int f, int nth)
{
    HexMap m = w.M;
    int[] entries = OwnEntries(w, f).OrderBy(t => m.Col[t]).ToArray();
    if (entries.Length == 0) return;
    int from = entries[(nth - 1) % entries.Length];
    UnitState[] squads = w.U.Where(u => u.Alive && u.Side == f && u.Type != UnitType.Log && !IsPlayerT(u.Type)).ToArray();
    if (squads.Select(u => u.Lead).Distinct().Count() >= w.C.MaxBattalions) return;
    bool Barrage()
    {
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
        if (best is null) return false;
        StratNode target = s.Nodes[best.Target];
        int reach = Hdist(m, best.Tile, target.Tile);
        bool guns = reach >= Tc(w, UnitType.Art).MinRange + 8 && nth % 2 == 0; // in tank range, every other time a battery all the same
        UnitType type = reach <= Tc(w, UnitType.Inf).Range + w.C.HeightRangeBonus ? UnitType.Inf : reach <= Tc(w, UnitType.Tank).Range + w.C.HeightRangeBonus && !guns ? UnitType.Tank : UnitType.Art;
        if (!AddBattalion(w, s, type, f, from, best, best.Tile, $"barrage point on the {target.Kind} at {Tn(w, target.Tile)}", target.Tile)) return false;
        LogEvent(w, $"{SideName(f)} {type} platoon from {Tn(w, from)} to the barrage point at {Tn(w, best.Tile)}");
        return true;
    }
    bool Assault()
    {
        (StratNode point, float odds) = PickAssault(w, s, f, from, -1);
        if (point is null || odds < 0.5f) return false;
        StratNode target = s.Nodes[point.Target];
        if (!AddBattalion(w, s, UnitType.Inf, f, from, point, point.Tile, $"to storm the {target.Kind} at {Tn(w, target.Tile)}, {Odds(odds)} to 1", -1, true)) return false;
        LogEvent(w, $"{SideName(f)} assaulters from {Tn(w, from)} to storm the {target.Kind} at {Tn(w, target.Tile)} ({Odds(odds)} to 1)");
        return true;
    }
    if ((nth - 1) / 2 % 2 == 0) { if (!Barrage()) Assault(); }
    else if (!Assault()) Barrage();
}
