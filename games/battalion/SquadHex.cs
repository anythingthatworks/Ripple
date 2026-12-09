// The hex a squad holds in its battalion's formation around the anchor (the lead squad's hex or destination): infantry in a
// wedge (left, right, one behind), tanks in a line abreast, guns side by side, all facing the enemy (Blue faces north, Red
// south). Taken, or no good for the type: the nearest good hex within two.
int SquadHex(World w, UnitType type, int side, int slot, int anchor)
{
    if (slot <= 0 || anchor < 0) return anchor;
    (int ox, int oz) = (type, slot) switch
    {
        (UnitType.Tank, 1) => (-1, 0),
        (UnitType.Tank, 2) => (1, 0),
        (UnitType.Tank, 3) => (-2, 0),
        (UnitType.Art, 1) => (1, 0),
        (_, 1) => (-1, 0),
        (_, 2) => (1, 0),
        (_, 3) => (0, 1),
        _ => (slot - 2, 0),
    };
    if (side == 1) (ox, oz) = (-ox, -oz);
    int t = CubeIdx(w.M.W, w.M.H, w.M.Cx[anchor] + ox, w.M.Cz[anchor] + oz);
    if (t >= 0 && SquadOk(w, type, side, t)) return t;
    int near = NearestWhere(w, t >= 0 ? t : anchor, 2, x => x != anchor && SquadOk(w, type, side, x));
    return SquadOk(w, type, side, near) && near != anchor ? near : anchor;
}
