// A unit fired (supply was before): it gets a used ammo trigger, and when its supply has just dropped under LogDeliverBelow
// its battalion's truck, standing by, is told the squad needs supply.
void AmmoUsed(World w, ref UnitState u, float before)
{
    float max = Tc(w, u.Type).MaxSupply;
    Trigger(w, ref u, "used ammo", $"supply {(max > 0 ? u.Supply / max * 100 : 0):0}%");
    SupplyDropped(w, u, before);
}
