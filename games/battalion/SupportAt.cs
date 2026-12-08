// Power of friendly units (other than u) that could fire on enemies attacking hex h.
float SupportAt(World w, UnitState u, int h)
{
    float s = 0;
    foreach (UnitState f in w.U)
    {
        if (!f.Alive || f.Side != u.Side || f.Id == u.Id || f.Type == UnitType.Log) continue;
        int d = Hdist(w.M, f.Tile, h);
        TypeCfg art = Tc(w, UnitType.Art);
        if (f.Type == UnitType.Art ? d >= art.MinRange - 1 && d <= art.Range : d <= RangeOf(w, f.Type, f.Tile, h) + 1) s += Pow(w, f.Type) * f.Strength / 100;
    }
    return s;
}
