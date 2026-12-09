// What the in-game overlay shows for a unit: its battalion (a truck: the battalion it serves) and the lead squad's last
// decision, with every objective it could choose and the terms of each score.
NetDecision DecisionOf(World w, int unitId)
{
    HexMap m = w.M;
    float hm = w.C.HexMeters;
    UnitState u = Un(w, unitId);
    int lead = u.Type == UnitType.Log ? (HasUnit(w, u.Owner) ? Un(w, u.Owner).Lead : u.Id) : u.Lead >= 0 ? u.Lead : u.Id;
    if (!HasUnit(w, lead)) lead = u.Id;
    UnitState l = Un(w, lead);
    ImmutableArray<int> squads = w.U.Where(v => v.Alive && v.Type != UnitType.Log && (v.Id == lead || v.Lead == lead)).Select(v => v.Id).ToImmutableArray();
    float str = squads.Length == 0 ? l.Strength : squads.Average(id => Un(w, id).Strength);
    Vector2 at = UnitPos(m, hm, l);
    bool hasGoal = l.GoalId >= 0 && l.GoalId < m.Objs.Length;
    Vector2 goal = hasGoal ? HexCenter(m, hm, m.Objs[l.GoalId].Center) : at;
    bool hasDest = l.P.Dest >= 0 && l.P.Dest < m.N;
    Vector2 dest = hasDest ? HexCenter(m, hm, l.P.Dest) : at;
    System.Globalization.CultureInfo inv = System.Globalization.CultureInfo.InvariantCulture;
    string F(float v) => v.ToString("0.##", inv);
    ImmutableArray<NetGoalMark> goals = GoalScores(w, l).OrderByDescending(g => g.Score).Select(g =>
    {
        Objective o = m.Objs[g.Obj];
        Vector2 c = HexCenter(m, hm, o.Center);
        string terms = $"{F(g.Value)} × {F(g.TypeF)} ÷ (1 + {g.Dist}/{F(w.C.DistScale)} + {F(g.Res)}/{F(w.C.ResScale)}) × crowd {F(g.Crowd)} × stick {F(g.Stick)}";
        return new NetGoalMark(c.X, c.Y, o.Kind.ToString(), g.Mode, g.Score, g.Obj == l.GoalId, terms);
    }).ToImmutableArray();
    ImmutableArray<string> chain = (l.Chain ?? "").Split(" → ", StringSplitOptions.RemoveEmptyEntries).ToImmutableArray();
    return new NetDecision(unitId, lead, l.Side, l.Type, str, squads, at.X, at.Y,
        hasGoal ? l.GoalMode : "", hasGoal ? m.Objs[l.GoalId].Kind.ToString() : "", goal.X, goal.Y, hasGoal,
        l.P.Kind, l.P.Node, l.P.Why, l.TrigName, dest.X, dest.Y, hasDest, chain, goals, l.Recent);
}
