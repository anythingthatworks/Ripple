// A squad used supply: while it is under LogDeliverBelow (however it got there: firing, standing or marching), its
// battalion's truck, when standing by, is told the squad needs supply (at most every 5 s, as there may be no way to it).
void SupplyDropped(World w, UnitState u)
{
    float max = Tc(w, u.Type).MaxSupply;
    if (max <= 0 || u.Type == UnitType.Log || u.Supply / max >= w.C.LogDeliverBelow) return;
    int lead = u.Lead >= 0 ? u.Lead : u.Id;
    if (!HasUnit(w, lead) || !HasUnit(w, Un(w, lead).Truck)) return;
    ref UnitState t = ref Un(w, Un(w, lead).Truck);
    if ((t.P.Kind == "standby" || t.P.Done) && Ago(w, t.LastDecideT) >= 5) PlanOver(w, ref t, "squad needs supply", $"#{u.Id} at {u.Supply / max * 100:0}%");
}
