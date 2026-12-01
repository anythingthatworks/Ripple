// Only enemy combat units block a hex (trucks do not see players, so players never block them).
bool StepBlocked(World w, UnitState u, int nx) => ((u.Type == UnitType.Log ? w.OccMaskL : w.OccMask)[nx] & (1 << (1 - u.Side))) != 0;
