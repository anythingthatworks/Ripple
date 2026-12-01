// The unit type that brings a side's mix closest to MixInf : MixTank : MixArt, and how many combat units it has.
(UnitType Type, int N) NextBuild(World w, int f)
{
    var c = w.C;
    int inf = 0, tank = 0, art = 0;
    foreach (var u in w.U)
    {
        if (!u.Alive || u.Side != f) continue;
        if (u.Type == UnitType.Inf) inf++; else if (u.Type == UnitType.Tank) tank++; else if (u.Type == UnitType.Art) art++;
    }
    var n = inf + tank + art;
    var tw = c.MixInf + c.MixTank + c.MixArt;
    (UnitType, float)[] opts = [(UnitType.Inf, c.MixInf / tw - inf / (n + 1f)), (UnitType.Tank, c.MixTank / tw - tank / (n + 1f)), (UnitType.Art, c.MixArt / tw - art / (n + 1f))];
    var best = opts[0];
    foreach (var o in opts) if (o.Item2 > best.Item2) best = o;
    return (best.Item1, n);
}
