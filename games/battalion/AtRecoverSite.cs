bool AtRecoverSite(World w, UnitState u) => RecoverSites(w, u).Any(d => Hdist(w.M, d, u.Tile) <= 1);
