bool HasUnit(World w, int id) => id > 0 && id < w.Ix.Length && w.Ix[id] >= 0 && w.U[w.Ix[id]].Alive;
