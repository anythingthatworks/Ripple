// A truck loads at its own entry roads (as much as it holds: supply there is unlimited), hands supply to every squad of its battalion next to it, and disbands at an entry road when told.
// Loading full (loaded) and handing out all it can (delivered) end its plan.
void LogiTick(World w, ref UnitState u, float dt)
{
    Config c = w.C;
    UnitState me = u;
    if (u.Cargo < c.LogCapacity && OwnEntries(w, u.Side).Any(e => Hdist(w.M, e, me.Tile) <= 1))
    {
        u.Cargo = Math.Min(c.LogCapacity, u.Cargo + c.LogLoadRate * dt); // supply at the entry roads is unlimited
        if (u.P.Kind == "resupply" && u.Cargo >= c.LogCapacity - 0.01f) PlanOver(w, ref u, "loaded", $"cargo {u.Cargo:0}");
    }
    if (HasUnit(w, u.Owner))
    {
        for (int i = 0; i < w.U.Length; i++)
        {
            ref UnitState o = ref w.U[i];
            if (!o.Alive || (o.Id != u.Owner && o.Lead != u.Owner) || o.Type == UnitType.Log || Hdist(w.M, u.Tile, o.Tile) > 1) continue;
            float need = Tc(w, o.Type).MaxSupply - o.Supply;
            float a = Math.Min(Math.Min(c.LogTransferRate * dt, need), u.Cargo);
            if (a > 0) { o.Supply += a; u.Cargo -= a; u.Delivered += a; SupplyRose(w, o); }
        }
    }
    if (u.P.Kind == "deliver" && HasUnit(w, u.Owner))
    {
        UnitState o = Un(w, HasUnit(w, u.P.Target) ? u.P.Target : NeediestSquad(w, u.Owner)); // the squad it set out for
        float omax = Tc(w, o.Type).MaxSupply;
        if (u.Cargo <= 0.01f || o.Supply >= omax - 0.01f) PlanOver(w, ref u, "delivered", u.Cargo <= 0.01f ? "cargo empty" : $"#{o.Id} full");
    }
    // it keeps up with a battalion on the march
    if (u.P.Kind == "standby" && HasUnit(w, u.Owner) && Hdist(w.M, u.Tile, Un(w, u.Owner).Tile) > c.LogWaitDist + 4 && Ago(w, u.LastDecideT) >= 5) PlanOver(w, ref u, "battalion moved on", "");
    if (u.P.Kind == "disband" && Hdist(w.M, u.Tile, u.P.Dest) <= 1)
    {
        u.Cargo = 0;
        u.Alive = false;
        u.Strength = 0;
        LogEvent(w, $"{SideName(u.Side)} truck #{u.Id} disbanded");
    }
}
