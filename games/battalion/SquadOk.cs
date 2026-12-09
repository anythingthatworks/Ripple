// A hex a squad of this type may stand on: passable, and for vehicles not an objective hex the side does not own.
bool SquadOk(World w, UnitType type, int side, int h) =>
    Passable(w, type, h) && !(type != UnitType.Inf && w.M.Feat[h] != Feature.None && w.Owner[h] != side);
