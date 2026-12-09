// Dry: the battalion's supply (a lead squad answers for its battalion) below DryBelow, and it stays dry until DryUntil while
// it goes to resupply.
bool NeedsSupply(World w, UnitState u)
{
    if (Tc(w, u.Type).MaxSupply <= 0) return false;
    bool on = u.P.Node == "resupply";
    return BattalionSupply(w, u) < (on ? w.C.DryUntil : w.C.DryBelow);
}
