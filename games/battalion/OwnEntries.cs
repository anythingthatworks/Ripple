// The entry roads a side still holds: spawn points, depots, recovery sites.
int[] OwnEntries(World w, int f) => w.M.Entries[f].Where(e => w.Owner[e] == f).ToArray();
