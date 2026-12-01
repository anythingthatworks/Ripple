string Tn(World w, int t) => t < 0 ? "-" : $"({w.M.Col[t]},{w.M.Row[t]})";
