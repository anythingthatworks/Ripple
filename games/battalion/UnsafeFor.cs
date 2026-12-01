// Logistics never route into hexes above LogMaxThreat (their own threat map leaves players out).
bool UnsafeFor(World w, int f, int t) => w.F[f].ThLog[t] > w.C.LogMaxThreat;
