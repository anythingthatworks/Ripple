// A platoon's supply trucks (one unit of two, TypeCfg.Bodies, always together) load at their own entry roads (as much as they hold: supply there is unlimited), hand supply to every squad of its platoon next to them, and disband at an entry road when told.
// Loading full (loaded) and handing out all it can (delivered) end its plan.
void LogiTick(World w, ref UnitState u, float dt)
{
    Config c = w.C;
    UnitState me = u;
    u.Cargo = Math.Min(u.Cargo, CargoMax(w, u)); // a truck lost takes its load with it
    if (u.Cargo < CargoMax(w, u) && OwnEntries(w, u.Side).Any(e => Hdist(w.M, e, me.Tile) <= 1))
    {
        u.Cargo = Math.Min(CargoMax(w, u), u.Cargo + c.LogLoadRate * dt); // supply at the entry roads is unlimited
        if (u.P.Kind == "resupply" && u.Cargo >= CargoMax(w, u) - 0.01f) PlanOver(w, ref u, "loaded", $"cargo {u.Cargo:0}");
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
