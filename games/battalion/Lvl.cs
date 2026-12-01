// Terrain level for the step rule: hill level 0..4, a river without bridge is -1.
int Lvl(World w, int t) => Wet(w, t) ? -1 : w.M.Elev[t];
