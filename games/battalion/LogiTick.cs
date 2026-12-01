// A truck loads at its own entry roads, hands supply to its platoon when next to it, and disbands at an entry road when told.
void LogiTick(World w, ref UnitState u, float dt)
{
    var c = w.C;
    var f = w.F[u.Side];
    var me = u;
    if (u.Cargo < c.LogCapacity && OwnEntries(w, u.Side).Any(e => Hdist(w.M, e, me.Tile) <= 1))
    {
        var a = Math.Min(Math.Min(c.LogLoadRate * dt, c.LogCapacity - u.Cargo), f.E.Supply);
        u.Cargo += a;
        f.E = f.E with { Supply = f.E.Supply - a };
    }
    if (HasUnit(w, u.Owner))
    {
        ref var o = ref Un(w, u.Owner);
        if (Hdist(w.M, u.Tile, o.Tile) <= 1)
        {
            var need = Tc(w, o.Type).MaxSupply - o.Supply;
            var a = Math.Min(Math.Min(c.LogTransferRate * dt, need), u.Cargo);
            if (a > 0) { o.Supply += a; u.Cargo -= a; u.Delivered += a; }
        }
    }
    if (u.P.Kind == "disband" && Hdist(w.M, u.Tile, u.P.Dest) <= 1)
    {
        f.E = f.E with { Supply = f.E.Supply + u.Cargo };
        u.Cargo = 0;
        u.Alive = false;
        u.Strength = 0;
        LogEvent(w, $"{SideName(u.Side)} truck #{u.Id} disbanded");
    }
}
