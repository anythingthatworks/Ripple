// Units decide the moment something happens to them: every phase that raises triggers ends with this, so a trigger is
// answered in the frame it came in. Battalions decide through their lead squad (SquadsPhase); then every follower squad takes
// up its lead's plan (FollowLead). While Config.SquadsHold, only trucks decide: squads let their triggers go.
void DecidePhase(World w)
{
    SquadsPhase(w);
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive || u.Pending.Length == 0 || IsPlayerT(u.Type)) continue;
        if (w.C.SquadsHold && u.Type != UnitType.Log) { u.Pending = ImmutableArray<Trig>.Empty; continue; }
        if (u.P.Node is "carry" or "fetch" && !u.P.Done) { u.Pending = ImmutableArray<Trig>.Empty; continue; }
        if (u.Lead >= 0 && u.Lead != u.Id && HasUnit(w, u.Lead)) continue;
        if (Ago(w, u.LastDecideT) < w.C.MinTriggerGap) continue;
        ImmutableArray<Trig> reasons = u.Pending;
        u.Pending = ImmutableArray<Trig>.Empty;
        Decide(w, ref u, reasons);
    }
    if (w.C.SquadsHold) return;
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (u.Alive && u.Lead >= 0 && u.Lead != u.Id) FollowLead(w, ref u);
    }
}
