void MovePhase(World w)
{
    var dt = w.C.TickDt * w.C.Pace;
    for (var i = 0; i < w.U.Length; i++)
    {
        ref var u = ref w.U[i];
        if (!u.Alive || IsPlayerT(u.Type)) continue;
        Move(w, ref u, dt);
    }
}
