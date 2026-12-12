// Which way a unit faces, in radians (0 = north, clockwise): where it is going, else its target, destination or the point it is posted against, else the enemy.
float Heading(HexMap m, float hm, UnitState u, ImmutableSortedDictionary<int, Contact> known)
{
    Vector2 p = UnitPos(m, hm, u);
    int to = -1;
    if (u.NextTile >= 0) to = u.NextTile;
    else if (u.P.Target >= 0 && known.TryGetValue(u.P.Target, out Contact c)) to = c.Tile;
    else if (u.P.Dest >= 0 && u.P.Dest != u.Tile) to = u.P.Dest;
    else if (u.P.Aim >= 0 && u.P.Aim != u.Tile) to = u.P.Aim;
    if (to < 0) return u.Side == 0 ? 0 : MathF.PI;
    Vector2 d = HexCenter(m, hm, to) - p;
    return d.LengthSquared() < 1 ? (u.Side == 0 ? 0 : MathF.PI) : MathF.Atan2(d.X, -d.Y);
}
