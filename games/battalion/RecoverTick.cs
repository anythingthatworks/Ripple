// Strength rebuilds only near a recovery site, while unengaged and not moving (free: there is no economy): the wounded are patched up and
// vehicles mended, but the dead do not come back (Fit).
// A battalion retreating to recover is recovered once it is back over HurtUntil.
void RecoverTick(World w, ref UnitState u, float dt)
{
    u.Recovering = false;
    if (u.Strength >= u.Fit || u.Moving || !Unengaged(w, u) || !AtRecoverSite(w, u)) return;
    float a = Math.Min(Tc(w, u.Type).RecoverRate * dt, u.Fit - u.Strength);
    if (a <= 0) return;
    u.Strength += a;
    u.Recovering = true;
    int lead = u.Lead >= 0 ? u.Lead : u.Id;
    if (HasUnit(w, lead) && Un(w, lead).P.Node == "retreat" && !NeedsRecover(w, Un(w, lead))) PlanOver(w, ref Un(w, lead), "recovered", $"strength {BattalionStrength(w, Un(w, lead)):0}%");
}
