// Forest and high ground hide a unit that has not fired from its hex.
bool ConcealingHex(World w, int t) => w.Forest[t] || w.M.Elev[t] >= w.C.ConcealElev;
