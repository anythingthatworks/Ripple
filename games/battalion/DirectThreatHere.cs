bool DirectThreatHere(World w, UnitState u, Ctx k) => k.CombatKnown.Any(e => e.Type != UnitType.Art && CanThreat(w, e, u.Tile));
