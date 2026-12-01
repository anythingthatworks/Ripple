bool NearDepot(World w, int f, int t) => DepotsOf(w, f).Any(d => Hdist(w.M, d, t) <= 1);
