// The unit with this id, by reference, in the world being worked on.
ref UnitState Un(World w, int id) => ref w.U[w.Ix[id]];
