// Platoons that have had enough, every tick. One under fire with too few of its bodies left (assaulters under BreakAssault, others under BreakHold of what they came with) is no
// longer fit to fight: what is left of it goes back to the nearest of its side's supply points and leaves the battle there (Upkeep), by truck once out of sight of the enemy. The point an assault broke on is
// remembered (SideStats.Beaten). A battery that an enemy gets close to moves to a safe place further back and fires on from there.
void FallBackPhase(World w, StrategyMap s)
{
    Config c = w.C;
    for (int i = 0; i < w.U.Length; i++)
    {
        UnitState l = w.U[i];
        if (!l.Alive || l.Type == UnitType.Log || IsPlayerT(l.Type) || l.Lead != l.Id || l.P.Node == "withdraw") continue;
        int[] squads = Enumerable.Range(0, w.U.Length).Where(j => w.U[j].Alive && w.U[j].Lead == l.Id && w.U[j].Type != UnitType.Log).ToArray();
        // in the mission a platoon is what was deployed together (often one squad alone): weighed against the squads it has, not a full platoon
        float left = squads.Sum(j => w.U[j].Strength) / (100 * Math.Max(1, w.C.Mission ? squads.Length : Tc(w, l.Type).Squads));
        if (left < (l.Assaulter ? c.BreakAssault : c.BreakHold) && squads.Any(j => Ago(w, w.U[j].LastHitT) < 30))
        {
            int home = NearestEntry(w, l.Side, l.Tile);
            if (l.Assaulter && l.P.Post >= 0 && l.P.Post < s.Nodes.Length && s.Nodes[l.P.Post].Target >= 0)
                w.F[l.Side].S = w.F[l.Side].S with { Beaten = w.F[l.Side].S.Beaten.SetItem(s.Nodes[l.P.Post].Target, w.T) };
            foreach (int j in squads)
            {
                ref UnitState u = ref w.U[j];
                u.P = new PlanState { Kind = "retreat", Node = "withdraw", Dest = home, Safe = true, StopAdj = true, T = w.T, Why = $"{left * 100:0}% of the platoon left: falling back to {Tn(w, home)}" };
                u.HasPath = false;
                u.PathFail = false;
            }
            LogEvent(w, $"{SideName(l.Side)} {UnitName(l)}'s platoon falls back, {left * 100:0}% left");
            continue;
        }
        if (l.Type != UnitType.Art || IsMid(l) || Ago(w, l.LastRelocateT) < 60) continue;
        Contact[] foes = w.F[l.Side].Contacts.Values.Where(k => !k.Heard && k.Type is not (UnitType.Log or UnitType.Art) && Ago(w, k.T) < 20).ToArray();
        if (!foes.Any(k => Hdist(w.M, k.Tile, l.Tile) <= c.ArtSafe)) continue;
        int best = -1, bd = int.MaxValue;
        foreach (int h in InRadius(w.M, l.Tile, 2 * c.ArtSafe))
        {
            int d = Hdist(w.M, l.Tile, h);
            if (d >= bd || w.Occ[h] != 0 || w.Territory[h] != l.Side || !SquadOk(w, UnitType.Art, l.Side, h) || foes.Any(k => Hdist(w.M, k.Tile, h) <= c.ArtSafe + 6)) continue;
            (best, bd) = (h, d);
        }
        if (best < 0) continue;
        foreach (int j in squads)
        {
            ref UnitState u = ref w.U[j];
            u.LastRelocateT = w.T;
            u.P = u.P with { Dest = SquadHex(w, u.Type, u.Side, u.Slot, best), Done = false, Why = $"enemy close: the guns move back to {Tn(w, best)}" };
        }
        LogEvent(w, $"{SideName(l.Side)} {UnitName(l)}'s battery moves back from the enemy");
    }
}
