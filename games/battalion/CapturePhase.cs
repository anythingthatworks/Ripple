// An infantry unit (or a player) alone on an objective hex, or in a town next to it, with no enemy on or next to it, captures it after CaptureTime
// (BaseCaptureTime for an entry road). A side that loses every entry road loses the battle. Taking an objective ends the plans of the units that went for it
// (objective taken); then units answer their triggers (DecidePhase).
void CapturePhase(World w)
{
    Config c = w.C;
    float dt = c.TickDt * c.Pace;
    HexMap m = w.M;
    int[] infAt = Enumerable.Repeat(-1, m.N).ToArray();
    for (int i = 0; i < w.U.Length; i++)
        if (w.U[i].Alive && w.U[i].Ride < 0 && (w.U[i].Type is UnitType.Inf or UnitType.Player) && infAt[w.U[i].Tile] < 0) infAt[w.U[i].Tile] = i;
    foreach (int p in m.Objs.Where(o => o.Kind is ObjKind.City or ObjKind.Factory or ObjKind.Oil).SelectMany(o => o.Tiles).Concat(m.Entries[0]).Concat(m.Entries[1]))
    {
        int ui = infAt[p];
        if (ui < 0 && m.Feat[p] == Feature.City) foreach (int x in m.Nb[p]) if (infAt[x] >= 0 && w.Owner[p] != w.U[infAt[x]].Side) { ui = infAt[x]; break; }
        if (ui >= 0)
        {
            UnitState u = w.U[ui];
            int enemy = 1 << (1 - u.Side);
            if (w.Owner[p] != u.Side && (w.OccMask[p] & enemy) == 0 && !m.Nb[p].Any(n => (w.OccMask[n] & enemy) != 0))
            {
                if (w.CapF[p] != u.Side) { w.CapF[p] = u.Side; w.CapT[p] = 0; }
                w.CapT[p] += dt;
                float need = m.Feat[p] == Feature.Entry ? c.BaseCaptureTime : c.CaptureTime;
                if (w.CapT[p] >= need)
                {
                    w.Owner[p] = u.Side;
                    w.CapT[p] = 0;
                    w.CapF[p] = -1;
                    FacW f = w.F[u.Side];
                    f.S = f.S with { Caps = f.S.Caps + 1 };
                    int oid = m.ObjAt[p];
                    if (oid >= 0 && ObjControl(w, u.Side, m.Objs[oid]) == "ours") LogEvent(w, $"{SideName(u.Side)} captured the {m.Feat[p]} at {Tn(w, m.Objs[oid].Center)}");
                    if (oid >= 0 && ObjControl(w, u.Side, m.Objs[oid]) == "ours")
                        for (int j = 0; j < w.U.Length; j++)
                        {
                            ref UnitState v = ref w.U[j];
                            if (v.Alive && v.Side == u.Side && v.GoalId == oid && v.GoalMode == "CAPTURE" && !v.P.Done)
                            {
                                v.P = v.P with { Done = true };
                                Trigger(w, ref v, "objective taken", $"captured {m.Objs[oid].Kind}");
                            }
                        }
                    if (m.Feat[p] == Feature.Entry)
                    {
                        int loser = 1 - u.Side;
                        LogEvent(w, $"{SideName(u.Side)} cut {SideName(loser)}'s entry road {Tn(w, p)}");
                        if (OwnEntries(w, loser).Length == 0 && w.Winner < 0)
                        {
                            w.Winner = u.Side;
                            LogEvent(w, $"{SideName(u.Side)} WINS: all enemy entry roads captured. Next battle in 30 s");
                        }
                    }
                }
                continue;
            }
        }
        w.CapT[p] = 0;
        w.CapF[p] = -1;
    }
    DecidePhase(w);
}
