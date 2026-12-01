bool ArrivedAt(World w, UnitState u) => u.P.StopAdj ? Hdist(w.M, u.Tile, u.P.Dest) <= 1 : u.Tile == u.P.Dest;
