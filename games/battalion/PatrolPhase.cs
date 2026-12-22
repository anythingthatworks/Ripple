// The mission's patrols: a lead squad walks its beat (PatrolRoute) up and back, pausing half a minute at each waypoint, and its other squad marches with it
// and takes the best spot near it to fight from (SupportPhase: cover, and its friends). In contact (it saw or was hit by the enemy in the last 30 s) the lead
// stops where it is and holds, so the squads settle into cover around it and fight; once things are quiet it walks on. It waits at a waypoint for its other
// squad to come within 3 hexes.
void PatrolPhase(World w, Mission plan)
{
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive || u.P.Kind != "patrol" || u.Lead != u.Id || IsMid(u)) continue;
        bool contact = u.LastContactT > 1 && w.T - u.LastContactT < 30;
        if (contact)
        {
            if (u.P.Dest != u.Tile) u.P = u.P with { Dest = u.Tile, Until = -1, Done = false, Why = "patrol in contact: holding, the squads in cover around" };
            continue;
        }
        if (u.Tile != u.P.Dest && u.P.Dest >= 0) continue; // on its way
        int[] route = PatrolRoute(w.M, w.C.HexMeters, plan, u.Call.Length > 1 && u.Call[1] == 'B' ? 1 : 0);
        if (route.Length == 0) continue;
        if (u.P.Until < 0) { u.P = u.P with { Until = w.T + 30, Why = "patrol pausing in cover" }; continue; }
        if (w.T < u.P.Until) continue;
        int me = u.Id, here = u.Tile;
        bool together = w.U.All(v => !v.Alive || v.Lead != me || v.Id == me || Hdist(w.M, v.Tile, here) <= 3);
        if (!together) continue;
        // up and back along the beat: 0 1 2 3 4 3 2 1 0 1 ...
        int step = u.P.Step + 1, n = route.Length, cycle = Math.Max(1, 2 * n - 2), k = step % cycle;
        int next = route[k < n ? k : cycle - k];
        u.P = u.P with { Step = step, Dest = next, Aim = next, Until = -1, Done = false, T = w.T, Why = $"on patrol, to waypoint {(k < n ? k : cycle - k) + 1} of {n}" };
    }
}
