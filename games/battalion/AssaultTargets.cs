// The enemies a side's infantry is assaulting.
ImmutableHashSet<int> AssaultTargets(World w, int f) =>
    w.U.Where(v => v.Alive && v.Side == f && v.Type == UnitType.Inf && v.P.Kind == "assault" && v.P.Target >= 0).Select(v => v.P.Target).ToImmutableHashSet();
