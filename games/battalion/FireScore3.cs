// v3 fire control: prefer pinned (by our side), weakened and assaulted targets (lower is better).
float FireScore3(World w, UnitState u, UnitState e, float d) =>
    d - (PinnedBy(w, u.Side, e.Id) ? w.C.FocusBonus : 0) - (100 - e.Strength) / 30 - (u.P.Target == e.Id ? 10 : 0) - (u.Focus == e.Id ? 100 : 0);
