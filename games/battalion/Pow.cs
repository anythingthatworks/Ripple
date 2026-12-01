// Combat power of a unit type (testbed pow).
float Pow(World w, UnitType t) => t switch
{
    UnitType.Inf or UnitType.Player => w.C.PowInf,
    UnitType.Tank => w.C.PowTank,
    UnitType.Art => w.C.PowArt,
    UnitType.Ifv => w.C.PowTank * 0.75f,
    _ => 0,
};
