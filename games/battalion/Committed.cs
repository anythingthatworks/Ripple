// The power (and infantry count) of side f's units other than exceptId that chose objective oid. Units recovering or
// resupplying count for nothing.
(float P, int Inf) Committed(World w, int f, int oid, int exceptId)
{
    float p = 0;
    int inf = 0;
    foreach (UnitState v in w.U)
    {
        if (!v.Alive || v.Side != f || v.Type == UnitType.Log || v.Id == exceptId || v.GoalId != oid) continue;
        float up = v.P.Node is "recover" or "supply" ? 0 : Pow(w, v.Type) * v.Strength / 100;
        p += up;
        if (v.Type == UnitType.Inf && up > 0) inf++;
    }
    return (p, inf);
}
