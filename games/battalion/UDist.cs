float UDist(World w, UnitState u, UnitState v)
{
    (int A, float WA, int B, float WB) p = PosW(v);
    return p.WA * UDistT(w, u, p.A) + (p.B >= 0 ? p.WB * UDistT(w, u, p.B) : 0);
}
