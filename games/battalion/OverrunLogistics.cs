// A supply truck reached by an enemy combat unit is destroyed with its cargo.
void OverrunLogistics(World w)
{
    for (var i = 0; i < w.U.Length; i++)
    {
        ref var u = ref w.U[i];
        if (!u.Alive || u.Type != UnitType.Log) continue;
        if ((w.OccMask[u.Tile] & (1 << (1 - u.Side))) == 0) continue;
        var by = -1;
        for (var j = 0; j < w.U.Length; j++)
            if (w.U[j].Alive && w.U[j].Side != u.Side && w.U[j].Type != UnitType.Log && w.U[j].Tile == u.Tile) { by = j; break; }
        if (by < 0) continue;
        var f = w.F[u.Side];
        f.E = f.E with { OverrunLost = f.E.OverrunLost + u.Cargo };
        u.Cargo = 0;
        LogEvent(w, $"{SideName(u.Side)} truck #{u.Id} overrun by {w.U[by].Type} #{w.U[by].Id}: cargo lost");
        Kill(w, ref u, w.U[by].Id);
    }
}
