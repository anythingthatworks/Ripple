// Dry: supply below DryBelow, and stays dry until DryUntil while resupplying.
bool NeedsSupply(World w, UnitState u)
{
    var max = Tc(w, u.Type).MaxSupply;
    if (max <= 0) return false;
    var on = u.P.Node == "supply";
    return u.Supply / max < (on ? w.C.DryUntil : w.C.DryBelow);
}
