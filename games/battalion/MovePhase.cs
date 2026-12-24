// Every AI unit moves along its plan; then units answer their triggers (arrived, no path). While Config.SquadsHold, squads move only to
// the hex their battalion's orders give them (to a post, AddBattalion; around their lead, SupportPhase; storming, AssaultPhase; back home, FallBackPhase), on foot or by truck (RidePhase). A
// battalion marches together: squads that get ahead of the lead squad wait for it, and it waits for those behind.
void MovePhase(World w, StrategyMap s, Mission plan, Vector2? air)
{
    float dt = w.C.TickDt * w.C.Pace;
    if (w.C.Mission) PatrolPhase(w, plan);
    if (w.C.Mission) GepardPhase(w, plan, air);
    FallBackPhase(w, s);
    AssaultPhase(w, s);
    RidePhase(w);
    SupportPhase(w);
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive || IsPlayerT(u.Type) || u.Ride >= 0) continue;
        if (u.Type == UnitType.Log && u.P.Node == "carry" && (w.T < u.RideT || u.P.Dest < 0)) { u.Moving = false; continue; } // the men are climbing on
        if (w.C.SquadsHold && u.Type != UnitType.Log)
        {
            if (u.P.Node is not ("post" or "approach" or "storm" or "withdraw") || (u.Tile == u.P.Dest && !IsMid(u)) || (!IsMid(u) && u.P.Node is not ("storm" or "withdraw") && WaitForSquads(w, u)) || HoldsForBound(w, u)) { u.Moving = false; continue; }
        }
        Move(w, ref u, dt);
    }
    DecidePhase(w);
}
