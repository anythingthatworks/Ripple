// Artillery stays away from a position it fled (shoot and scoot) for AbandonMemory world seconds.
bool AbandonedNear(World w, UnitState u, int h) =>
    u.Type == UnitType.Art && u.AbandonTile >= 0 && Ago(w, u.AbandonT) < Tc(w, UnitType.Art).AbandonMemory &&
    Hdist(w.M, u.AbandonTile, h) <= Tc(w, UnitType.Art).AbandonRadius;
