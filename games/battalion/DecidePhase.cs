// Units decide only when something happened to them (their pending triggers), at most once per MinTriggerGap.
void DecidePhase(World w)
{
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive || u.Pending.Length == 0 || IsPlayerT(u.Type)) continue;
        if (Ago(w, u.LastDecideT) < w.C.MinTriggerGap) continue;
        ImmutableArray<Trig> reasons = u.Pending;
        u.Pending = ImmutableArray<Trig>.Empty;
        Decide(w, ref u, reasons);
    }
}
