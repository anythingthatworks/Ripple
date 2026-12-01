// How far toward the enemy a hex is (higher = further forward).
int AdvanceOf(World w, int f, int t) => Hdist(w.M, w.F[f].Base, t) - Hdist(w.M, w.F[1 - f].Base, t);
