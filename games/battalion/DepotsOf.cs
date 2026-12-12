// Where a side resupplies: its entry roads (trucks carry supply everywhere else).
int[] DepotsOf(World w, int f) => OwnEntries(w, f).ToArray();
