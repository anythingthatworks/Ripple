// Upkeep for every unit; downed players and the vehicle come back when their time is up.
void UpkeepPhase(World w)
{
    var dt = w.C.TickDt * w.C.Pace;
    for (var i = 0; i < w.U.Length; i++)
    {
        ref var u = ref w.U[i];
        if (!u.Alive)
        {
            if (IsPlayerT(u.Type) && u.DownUntil >= 0 && w.T >= u.DownUntil)
            {
                u.Strength = 100;
                u.DownUntil = -1;
                u.Supply = Tc(w, u.Type).MaxSupply;
                u.Alive = true;
                u.Hits = ImmutableArray<HitRec>.Empty;
            }
            continue;
        }
        Upkeep(w, ref u, dt);
    }
}
