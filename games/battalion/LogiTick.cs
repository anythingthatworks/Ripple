// A truck loads at its own entry roads, hands supply to every squad of its battalion next to it, and disbands at an entry road when told.
// Loading full (loaded) and handing out all it can (delivered) end its plan.
void LogiTick(World w, ref UnitState u, float dt)
{
    Config c = w.C;
    FacW f = w.F[u.Side];
    UnitState me = u;
    if (u.Cargo < c.LogCapacity && OwnEntries(w, u.Side).Any(e => Hdist(w.M, e, me.Tile) <= 1))
    {
        float a = Math.Min(Math.Min(c.LogLoadRate * dt, c.LogCapacity - u.Cargo), f.E.Supply);
        u.Cargo += a;
        f.E = f.E with { Supply = f.E.Supply - a };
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
        UnitState o = Un(w, NeediestSquad(w, u.Owner));
        float omax = Tc(w, o.Type).MaxSupply;
        if (u.Cargo <= 0.01f || o.Supply >= omax - 0.01f) PlanOver(w, ref u, "delivered", u.Cargo <= 0.01f ? "cargo empty" : "battalion full");
    }
    if (u.P.Kind == "disband" && Hdist(w.M, u.Tile, u.P.Dest) <= 1)
    {
        f.E = f.E with { Supply = f.E.Supply + u.Cargo };
        u.Cargo = 0;
        u.Alive = false;
        u.Strength = 0;
        LogEvent(w, $"{SideName(u.Side)} truck #{u.Id} disbanded");
    }
}
