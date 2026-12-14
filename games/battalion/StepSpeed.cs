// How fast a unit goes now (hexes per second of battle on good ground): slower without supply and under fire.
float StepSpeed(World w, UnitState u)
{
    float sp = Tc(w, u.Type).Speed;
    if (u.Type == UnitType.Inf) sp *= u.P.Node switch { "storm" => 1.9f, "withdraw" => 1.4f, _ => 1 }; // rushing, hurrying
    if (u.Type != UnitType.Log && !IsPlayerT(u.Type) && Tc(w, u.Type).MaxSupply > 0 && u.Supply <= 0) sp *= w.C.NoSupplySpeed;
    return sp * (1 - 0.7f * u.Supp);
}
