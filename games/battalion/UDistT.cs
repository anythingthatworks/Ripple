// Fractional hex distance from a unit's exact position to a hex: halfway between hexes counts half toward each.
float UDistT(World w, UnitState u, int t)
{
    (int A, float WA, int B, float WB) p = PosW(u);
    return p.WA * Hdist(w.M, p.A, t) + (p.B >= 0 ? p.WB * Hdist(w.M, p.B, t) : 0);
}
