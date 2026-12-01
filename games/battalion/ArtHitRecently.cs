float ArtHitRecently(World w, UnitState u) => u.Hits.Where(h => h.ByType == UnitType.Art && Ago(w, h.T) < 6).Sum(h => h.Dmg);
