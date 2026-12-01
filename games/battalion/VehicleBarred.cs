// Only infantry can capture, so vehicles never park on an objective hex their side does not own (it would block the infantry).
bool VehicleBarred(World w, UnitState u, int h) =>
    u.Type != UnitType.Inf && u.Type != UnitType.Log && !IsPlayerT(u.Type) && w.M.Feat[h] != Feature.None && w.Owner[h] != u.Side;
