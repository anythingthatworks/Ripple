bool FreeFor(World w, UnitState u, int h) => Passable(w, u.Type, h) && (h == u.Tile || w.Occ[h] == 0) && !VehicleBarred(w, u, h);
