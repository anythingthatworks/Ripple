// A lead squad's battalion's mean supply, as a fraction of full (any other unit: its own; 1 for units without supply).
float BattalionSupply(World w, UnitState u)
{
    float max = Tc(w, u.Type).MaxSupply;
    if (max <= 0) return 1;
    return u.Lead == u.Id ? w.U.Where(v => v.Alive && v.Lead == u.Id && v.Type != UnitType.Log).Select(v => v.Supply / max).DefaultIfEmpty(u.Supply / max).Average() : u.Supply / max;
}
