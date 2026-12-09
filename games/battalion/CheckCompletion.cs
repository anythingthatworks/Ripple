// "Completed its objective" = the current plan is finished: it gets an objective complete trigger.
void CheckCompletion(World w, ref UnitState u)
{
    PlanState p = u.P;
    if (p.Done || IsPlayerT(u.Type)) return;
    Config c = w.C;
    TypeCfg t = Tc(w, u.Type);
    string why = null;
    if (p.Until >= 0 && w.T >= p.Until) why = "hold time over";
    else if (p.Node == "recover" && !NeedsRecover(w, u)) why = "recovered";
    else if (p.Node == "supply" && t.MaxSupply > 0 && !NeedsSupply(w, u)) why = "resupplied";
    else if (p.Target >= 0 && !w.F[u.Side].Contacts.ContainsKey(p.Target)) why = "target gone";
    else if (u.Type == UnitType.Log)
    {
        bool has = HasUnit(w, u.Owner);
        UnitState o = has ? Un(w, NeediestSquad(w, u.Owner)) : default;
        float omax = has ? Tc(w, o.Type).MaxSupply : 0;
        if (p.Kind == "deliver" && (!has || u.Cargo <= 0.01f || o.Supply >= omax - 0.01f)) why = "delivery done";
        else if (p.Kind == "resupply" && u.Cargo >= c.LogCapacity - 0.01f) why = "loaded";
        else if (p.Kind == "standby" && has && (o.Supply < omax * c.LogDeliverBelow || u.Cargo < c.LogCapacity * c.LogReloadFrac)) why = "platoon needs supply";
        else if (p.Moved && p.Dest >= 0 && ArrivedAt(w, u) && p.Kind != "disband") why = "arrived";
    }
    else if (u.GoalId >= 0 && u.GoalMode == "CAPTURE" && ObjControl(w, u.Side, w.M.Objs[u.GoalId]) == "ours") why = "objective taken";
    else if (p.Dynamic && p.Moved && AtTaskPoint(w, u)) why = "reached task point";
    else if (!p.Dynamic && p.Moved && p.Dest >= 0 && ArrivedAt(w, u)) why = "arrived";
    if (why is null && u.PathFail && p.Dest >= 0 && !ArrivedAt(w, u)) why = "no path";
    if (why is null) return;
    u.P = p with { Done = true };
    Trigger(w, ref u, "objective complete", why);
}
