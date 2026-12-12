// Logistics never route into hexes above LogMaxThreat (their own threat map leaves players out); while Config.NoDamage, only
// the enemy's territory is.
bool UnsafeFor(World w, int f, int t) => w.C.NoDamage ? w.Territory[t] == 1 - f : w.F[f].ThLog[t] > w.C.LogMaxThreat;
