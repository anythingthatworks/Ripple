// The unit type that brings a side's mix closest to MixInf : MixTank : MixArt, and how many battalions it has.
(UnitType Type, int N) NextBuild(World w, int f)
{
    Config c = w.C;
    int inf = 0, tank = 0, art = 0;
    foreach (UnitState u in w.U)
    {
        if (!u.Alive || u.Side != f || u.Lead != u.Id) continue;
        if (u.Type == UnitType.Inf) inf++; else if (u.Type == UnitType.Tank) tank++; else if (u.Type == UnitType.Art) art++;
    }
    int n = inf + tank + art;
    float tw = c.MixInf + c.MixTank + c.MixArt;
    (UnitType, float)[] opts = [(UnitType.Inf, c.MixInf / tw - inf / (n + 1f)), (UnitType.Tank, c.MixTank / tw - tank / (n + 1f)), (UnitType.Art, c.MixArt / tw - art / (n + 1f))];
    (UnitType, float) best = opts[0];
    foreach ((UnitType, float) o in opts) if (o.Item2 > best.Item2) best = o;
    return (best.Item1, n);
}
