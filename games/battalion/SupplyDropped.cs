// A squad's supply went down from before: if that took it under LogDeliverBelow, its battalion's truck (when standing by) is
// told the squad needs supply.
void SupplyDropped(World w, UnitState u, float before)
{
    float max = Tc(w, u.Type).MaxSupply;
    if (max <= 0 || u.Type == UnitType.Log || before / max < w.C.LogDeliverBelow || u.Supply / max >= w.C.LogDeliverBelow) return;
    int lead = u.Lead >= 0 ? u.Lead : u.Id;
    if (!HasUnit(w, lead) || !HasUnit(w, Un(w, lead).Truck)) return;
    ref UnitState t = ref Un(w, Un(w, lead).Truck);
    if (t.P.Kind == "standby" || t.P.Done) PlanOver(w, ref t, "squad needs supply", $"#{u.Id} at {u.Supply / max * 100:0}%");
}
