// Battalions before their decisions. A battalion whose lead squad is gone gets a new one (its lowest slot left), which also
// takes over the supply truck and re-plans. A follower squad does not decide for itself: what it sees or suffers goes to
// its lead squad as a trigger, and the battalion answers as one.
void SquadsPhase(World w)
{
    System.Collections.Generic.SortedDictionary<int, System.Collections.Generic.List<int>> groups = new System.Collections.Generic.SortedDictionary<int, System.Collections.Generic.List<int>>();
    for (int i = 0; i < w.U.Length; i++)
    {
        UnitState v = w.U[i];
        if (!v.Alive || v.Lead < 0 || v.Type == UnitType.Log) continue;
        if (!groups.TryGetValue(v.Lead, out System.Collections.Generic.List<int> l)) groups[v.Lead] = l = new System.Collections.Generic.List<int>();
        l.Add(i);
    }
    foreach ((int lead, System.Collections.Generic.List<int> members) in groups)
    {
        if (HasUnit(w, lead) && Un(w, lead).Lead == lead) continue;
        int ni = members.OrderBy(i => w.U[i].Slot).ThenBy(i => w.U[i].Id).First();
        int nid = w.U[ni].Id;
        foreach (int i in members) w.U[i].Lead = nid;
        w.U[ni].Slot = 0;
        w.U[ni].P = w.U[ni].P with { With = -1 };
        for (int i = 0; i < w.U.Length; i++)
            if (w.U[i].Alive && w.U[i].Type == UnitType.Log && w.U[i].Owner == lead) { w.U[i].Owner = nid; w.U[ni].Truck = w.U[i].Id; }
        Trigger(w, ref w.U[ni], "orders released", $"took over from lead squad #{lead}");
        LogEvent(w, $"{SideName(w.U[ni].Side)} #{nid} {w.U[ni].Type} leads its battalion (lead #{lead} lost)");
    }
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive || u.Lead < 0 || u.Lead == u.Id || u.Pending.Length == 0 || !HasUnit(w, u.Lead)) continue;
        foreach (Trig t in u.Pending)
            if (t.Kind is "took damage" or "shelled" or "used ammo" or "sees new enemy" or "saw friendly take damage" or "sees friendly that sees enemy")
                Trigger(w, ref Un(w, u.Lead), t.Kind, $"squad #{u.Id}: {t.Detail}");
        u.Pending = ImmutableArray<Trig>.Empty;
    }
}
