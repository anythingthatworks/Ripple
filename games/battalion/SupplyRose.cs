// A squad's supply went up (a depot, its truck): when its battalion was going to resupply and is now back over DryUntil,
// the lead is resupplied and plans again.
void SupplyRose(World w, UnitState u)
{
    int lead = u.Lead >= 0 ? u.Lead : u.Id;
    if (!HasUnit(w, lead)) return;
    ref UnitState l = ref Un(w, lead);
    if (l.P.Node == "resupply" && !NeedsSupply(w, l)) PlanOver(w, ref l, "resupplied", $"supply {BattalionSupply(w, l) * 100:0}%");
}
