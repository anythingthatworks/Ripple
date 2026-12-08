// A unit's exact position in metres: between its hex and the next by its progress.
Vector2 UnitPos(HexMap m, float hm, UnitState u)
{
    Vector2 a = HexCenter(m, hm, u.Tile);
    if (u.NextTile < 0 || u.Prog <= 0) return a;
    return Vector2.Lerp(a, HexCenter(m, hm, u.NextTile), Math.Clamp(u.Prog, 0, 1));
}
