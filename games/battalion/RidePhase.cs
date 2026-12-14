// Infantry platoons ride their two trucks wherever they have far to go and cannot see an enemy, every tick.
//  A platoon on foot with more than RideMin hexes to go to its post calls its trucks; when they stand with the lead squad and all its squads are close, the men climb on, and the
//  trucks drive off once the furthest has had time to run there (RideT). On board a squad is where its trucks are (Tile), digs no hole and fires no shot.
//  They get off when any of them, or the trucks, see an enemy (trucks do not count), when they are hit or shot at, when there is no way on, or when they are there, each squad
//  on a hex of its own beside the trucks, and the trucks go back to bringing supply. They stay on foot for a while after.
void RidePhase(World w)
{
    Config c = w.C;
    for (int i = 0; i < w.U.Length; i++)
    {
        UnitState l = w.U[i];
        if (!l.Alive || l.Type != UnitType.Inf || l.Lead != l.Id) continue;
        int[] squads = Enumerable.Range(0, w.U.Length).Where(j => w.U[j].Alive && w.U[j].Lead == l.Id && w.U[j].Type == UnitType.Inf).ToArray();
        bool has = HasUnit(w, l.Truck);
        bool aboard = squads.Any(j => w.U[j].Ride >= 0);
        bool Sees(UnitState u) => u.Spot.Any(id => HasUnit(w, id) && Un(w, id).Type != UnitType.Log);
        string alarm = squads.Any(j => Sees(w.U[j])) || (has && Sees(Un(w, l.Truck))) ? "enemy in sight"
            : squads.Any(j => Ago(w, w.U[j].LastHitT) < 5 || w.U[j].Supp > 0.1f) || (has && (Ago(w, Un(w, l.Truck).LastHitT) < 5 || Un(w, l.Truck).Supp > 0.1f)) ? "under fire" : "";
        bool marching = l.P.Dest >= 0 && l.P.Node is "post" or "approach" or "withdraw";
        if (aboard)
        {
            bool there = has && marching && Hdist(w.M, Un(w, l.Truck).Tile, l.P.Dest) <= 1;
            bool stuck = has && Un(w, l.Truck).PathFail;
            if (!has || alarm != "" || !marching || there || stuck)
            {
                Dismount(w, squads, has ? Un(w, l.Truck).Tile : l.Tile, w.T + (stuck ? 120 : 25));
                if (alarm != "") LogEvent(w, $"{SideName(l.Side)} {UnitName(l)}'s platoon off the trucks: {alarm}");
                if (has) ReleaseTruck(w, l.Truck);
                continue;
            }
            ref UnitState t = ref Un(w, l.Truck);
            if (t.P.Node != "carry" || t.P.Dest != l.P.Dest)
            {
                t.P = new PlanState { Kind = "carry", Node = "carry", Dest = l.P.Dest, StopAdj = true, T = w.T, Why = $"carrying {UnitName(l)}'s platoon to {Tn(w, l.P.Dest)}" };
                t.PathFail = false;
            }
            foreach (int j in squads)
            {
                ref UnitState u = ref w.U[j];
                u.Ride = t.Id;
                (u.Tile, u.NextTile, u.Prog, u.Moving, u.LastMoveT, u.StillT, u.Entrench) = (t.Tile, t.NextTile, t.Prog, true, w.T, 0, 0);
                (u.HasPath, u.PathDest, u.PathFail, u.Sidestep) = (false, -1, false, false);
                u.Path = ImmutableArray<int>.Empty;
            }
            continue;
        }
        if (!has) continue;
        ref UnitState truck = ref Un(w, l.Truck);
        bool wants = marching && alarm == "" && w.T >= l.WalkUntil && Hdist(w.M, l.Tile, l.P.Dest) > c.RideMin;
        int off = Hdist(w.M, truck.Tile, l.Tile);
        if (!wants || off > c.RideCall || (truck.P.Node == "fetch" && truck.PathFail))
        {
            if (truck.P.Node == "fetch" && truck.PathFail) foreach (int j in squads) w.U[j].WalkUntil = w.T + 60;
            if (truck.P.Node is "fetch" or "carry") ReleaseTruck(w, l.Truck);
            continue;
        }
        int stop = truck.Tile;
        int far = squads.Max(j => Hdist(w.M, w.U[j].Tile, stop));
        if (off <= 1 && !IsMid(truck) && far <= 4)
        {
            float leave = w.T + 6 + far * 10; // the furthest runs some 5 m/s
            truck.RideT = leave;
            truck.PathFail = false;
            truck.P = truck.P with { Node = "carry", Dest = -1 };
            foreach (int j in squads) (w.U[j].Ride, w.U[j].RideT) = (truck.Id, leave);
        }
        else if (truck.P.Node != "fetch" || truck.P.Dest != l.Tile)
        {
            truck.P = new PlanState { Kind = "fetch", Node = "fetch", Dest = l.Tile, StopAdj = true, T = w.T, Why = $"to pick up {UnitName(l)}'s platoon" };
            truck.PathFail = false;
        }
    }
}
