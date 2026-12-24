// The mission's Gepards (plan "sweep"): each drives its beat (GepardRoute) up and back, 15 s at each waypoint. When Red has an enemy in sight, or had one within
// the last 30 s (a player on foot: Contacts; or the gunship, air, while a Gepard's radar has it), each Gepard within 2 km advances on the nearest until it
// is 400 m from it (the gunship: 600 m) and stops there to fire; but never over 1.5 km from the great gun. Nothing in sight, it goes back to its beat.
void GepardPhase(World w, Mission plan, Vector2? air)
{
    if (plan.Gun < 0) return;
    HexMap m = w.M;
    int leash = 30;
    int over = air is { } a ? HexAt(m, w.C.HexMeters, a.X, a.Y) : -1;
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive || u.P.Kind != "sweep" || IsMid(u)) continue;
        int here = u.Tile, me = u.Id;
        int foe = -1, stand = 8;
        foreach (Contact k in w.F[u.Side].Contacts.Values)
            if (k.Type != UnitType.Log && Ago(w, k.T) < 30 && Hdist(m, k.Tile, here) <= 40 && Hdist(m, k.Tile, plan.Gun) <= leash + stand && (foe < 0 || Hdist(m, k.Tile, here) < Hdist(m, foe, here))) foe = k.Tile;
        if (over >= 0 && Hdist(m, over, here) <= 44 && Hdist(m, over, plan.Gun) <= leash + 12 && (foe < 0 || Hdist(m, over, here) < Hdist(m, foe, here))) (foe, stand) = (over, 12);
        if (foe >= 0)
        {
            int target = foe, off = stand;
            if (Hdist(m, here, target) <= off)
            {
                if (u.P.Dest != here) u.P = u.P with { Dest = here, Until = -1, Done = false, Why = "enemy in range: halted to fire" };
                continue;
            }
            if (u.P.Dest >= 0 && u.P.Dest != here && !u.P.Done && Math.Abs(Hdist(m, u.P.Dest, target) - off) <= 2) continue; // already on its way there
            // of the open hexes it can drive to, the one that brings it nearest that distance, and among those the nearest to it; not one another Gepard is making for.
            // Its orders are to march ("approach"): squads holding a "post" do not set foot on Blue's ground
            System.Collections.Generic.HashSet<int> taken = w.U.Where(v => v.Alive && v.P.Kind == "sweep" && v.Id != me).Select(v => v.P.Dest).ToHashSet();
            int dest = GepardReach(w, plan, here, leash).Where(t => t == here || (!m.Forest[t] && m.Feat[t] == Feature.None && !taken.Contains(t)))
                .MinBy(t => Math.Abs(Hdist(m, t, target) - off) * 100 + Hdist(m, t, here));
            if (dest != u.P.Dest) u.P = u.P with { Node = "approach", Dest = dest, Until = -1, Done = false, T = w.T, Why = "advancing on an enemy in sight" };
            continue;
        }
        if (u.P.Dest >= 0 && u.P.Dest != here && !u.P.Done) continue; // on its way
        if (u.P.Until < 0) { u.P = u.P with { Until = w.T + 15, Why = "watching the sky" }; continue; }
        if (w.T < u.P.Until) continue;
        int[] route = GepardRoute(w, plan, u.Call.Length > 2 ? u.Call[2] - '0' : 0);
        if (route.Length < 2) continue;
        int step = u.P.Step + 1, n = route.Length, cycle = 2 * n - 2, at = step % cycle;
        int next = route[at < n ? at : cycle - at];
        u.P = u.P with { Node = "approach", Step = step, Dest = next, Until = -1, Done = false, T = w.T, Why = $"on patrol, to waypoint {(at < n ? at : cycle - at) + 1} of {n}" };
    }
}
