bool ParkedFriendInf(World w, UnitState u, int t) =>
    w.U.Any(o => o.Alive && o.Id != u.Id && o.Side == u.Side && o.Type == UnitType.Inf && o.Tile == t && o.GoalId == u.GoalId && !o.Moving);
