// Upkeep for every unit; downed players and the vehicle come back when their time is up; a player bleeding too long dies. Then units answer their triggers.
void UpkeepPhase(World w)
{
    float dt = w.C.TickDt * w.C.Pace;
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive)
        {
            if (IsPlayerT(u.Type) && u.DownUntil >= 0 && w.T >= u.DownUntil && !w.HoldDead)
            {
                u.Strength = 100;
                u.DownUntil = -1;
                u.BleedUntil = -1;
                u.Supply = Tc(w, u.Type).MaxSupply;
                u.Alive = true;
                u.Hits = ImmutableArray<HitRec>.Empty;
            }
            continue;
        }
        if (u.Type == UnitType.Player && u.BleedUntil >= 0 && w.T >= u.BleedUntil)
        {
            Kill(w, ref u, 0); // bled out
            continue;
        }
        Upkeep(w, ref u, dt);
    }
    DecidePhase(w);
}
