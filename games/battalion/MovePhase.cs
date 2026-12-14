// Every AI unit moves along its plan; then units answer their triggers (arrived, no path). While Config.SquadsHold, squads move only to
// the hex their battalion's orders give them (to a post, AddBattalion; around their lead, SupportPhase; storming, AssaultPhase). A
// battalion marches together: squads that get ahead of the lead squad wait for it, and it waits for those behind.
void MovePhase(World w, StrategyMap s)
{
    float dt = w.C.TickDt * w.C.Pace;
    AssaultPhase(w, s);
    SupportPhase(w);
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive || IsPlayerT(u.Type)) continue;
        if (w.C.SquadsHold && u.Type != UnitType.Log)
        {
            if (u.P.Node is not ("post" or "approach" or "storm") || (u.Tile == u.P.Dest && !IsMid(u)) || (!IsMid(u) && u.P.Node != "storm" && WaitForSquads(w, u))) { u.Moving = false; continue; }
        }
        Move(w, ref u, dt);
    }
    DecidePhase(w);
}
