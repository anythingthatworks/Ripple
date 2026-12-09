// Every AI unit moves along its plan; then units answer their triggers (arrived, no path).
void MovePhase(World w)
{
    float dt = w.C.TickDt * w.C.Pace;
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive || IsPlayerT(u.Type)) continue;
        Move(w, ref u, dt);
    }
    DecidePhase(w);
}
