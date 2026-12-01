float UDist(World w, UnitState u, UnitState v)
{
    var p = PosW(v);
    return p.WA * UDistT(w, u, p.A) + (p.B >= 0 ? p.WB * UDistT(w, u, p.B) : 0);
}
