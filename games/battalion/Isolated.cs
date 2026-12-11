bool Isolated(World w, Contact c, Ctx k) => !k.CombatKnown.Any(o => o.Id != c.Id && Hdist(w.M, o.Tile, c.Tile) <= 8);
