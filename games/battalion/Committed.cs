// The power (and infantry count) of side f's units other than exceptId (and its battalion) that chose objective oid. Units recovering or
// resupplying count for nothing.
(float P, int Inf) Committed(World w, int f, int oid, int exceptId)
{
    float p = 0;
    int inf = 0;
    int lead = HasUnit(w, exceptId) ? Un(w, exceptId).Lead : -1;
    foreach (UnitState v in w.U)
    {
        if (!v.Alive || v.Side != f || v.Type == UnitType.Log || v.Id == exceptId || (lead >= 0 && v.Lead == lead) || v.GoalId != oid) continue;
        float up = v.P.Node is "retreat" or "resupply" ? 0 : Pow(w, v.Type) * v.Strength / 100;
        p += up;
        if (v.Type == UnitType.Inf && up > 0) inf++;
    }
    return (p, inf);
}
