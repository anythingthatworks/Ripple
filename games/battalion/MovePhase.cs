// Every AI unit moves along its plan; then units answer their triggers (arrived, no path). While Config.SquadsHold, only trucks move, and squads
// marching to their post.
void MovePhase(World w)
{
    float dt = w.C.TickDt * w.C.Pace;
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive || IsPlayerT(u.Type)) continue;
        if (w.C.SquadsHold && u.Type != UnitType.Log && (u.P.Node != "post" || (u.Tile == u.P.Dest && !IsMid(u)))) { u.Moving = false; continue; }
        Move(w, ref u, dt);
    }
    DecidePhase(w);
}
