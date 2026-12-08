float StepSpeed(World w, UnitState u)
{
    float sp = Tc(w, u.Type).Speed;
    if (u.Type != UnitType.Log && !IsPlayerT(u.Type) && Tc(w, u.Type).MaxSupply > 0 && u.Supply <= 0) sp *= w.C.NoSupplySpeed;
    return sp * (1 - 0.5f * u.Supp);
}
