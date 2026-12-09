// Units decide only when something happened to them (their pending triggers), at most once per MinTriggerGap. Battalions
// decide through their lead squad (SquadsPhase); then every follower squad takes up its lead's plan (FollowLead).
void DecidePhase(World w)
{
    SquadsPhase(w);
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive || u.Pending.Length == 0 || IsPlayerT(u.Type)) continue;
        if (u.Lead >= 0 && u.Lead != u.Id && HasUnit(w, u.Lead)) continue;
        if (Ago(w, u.LastDecideT) < w.C.MinTriggerGap) continue;
        ImmutableArray<Trig> reasons = u.Pending;
        u.Pending = ImmutableArray<Trig>.Empty;
        Decide(w, ref u, reasons);
    }
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (u.Alive && u.Lead >= 0 && u.Lead != u.Id) FollowLead(w, ref u);
    }
}
