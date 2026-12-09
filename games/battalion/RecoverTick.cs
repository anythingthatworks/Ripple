// Strength rebuilds only near a recovery site, while unengaged and not moving, paid from the side's supply (slowly when it runs out).
// A battalion retreating to recover is recovered once it is back over HurtUntil.
void RecoverTick(World w, ref UnitState u, float dt)
{
    u.Recovering = false;
    if (u.Strength >= 100 || u.Moving || !Unengaged(w, u) || !AtRecoverSite(w, u)) return;
    FacW f = w.F[u.Side];
    float c = w.C.RepairSupplyCost;
    float full = Math.Min(Tc(w, u.Type).RecoverRate * dt, 100 - u.Strength);
    float a = full;
    if (c > 0) { a = Math.Min(full, f.E.Supply / c); if (a < full * w.C.RepairNoSupplyFrac) a = full * w.C.RepairNoSupplyFrac; }
    if (a <= 0) return;
    u.Strength += a;
    f.E = f.E with { Supply = Math.Max(0, f.E.Supply - a * c) };
    u.Recovering = true;
    int lead = u.Lead >= 0 ? u.Lead : u.Id;
    if (HasUnit(w, lead) && Un(w, lead).P.Node == "retreat" && !NeedsRecover(w, Un(w, lead))) PlanOver(w, ref Un(w, lead), "recovered", $"strength {BattalionStrength(w, Un(w, lead)):0}%");
}
