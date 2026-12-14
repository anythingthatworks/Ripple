// A unit fired: it gets a used ammo trigger, and while its supply is under LogDeliverBelow
// its battalion's truck, standing by, is told the squad needs supply.
void AmmoUsed(World w, ref UnitState u)
{
    float max = Tc(w, u.Type).MaxSupply;
    Trigger(w, ref u, "used ammo", $"supply {(max > 0 ? u.Supply / max * 100 : 0):0}%");
    SupplyDropped(w, u);
}
