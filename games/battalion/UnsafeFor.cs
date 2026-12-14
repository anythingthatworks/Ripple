// Hexes a truck keeps off when it can: above LogMaxThreat (the side's threat map for trucks leaves players out).
bool UnsafeFor(World w, int f, int t) => w.F[f].ThLog[t] > w.C.LogMaxThreat;
