// The place nearest p that is clear of buildings and trunks by pad metres: out through the nearest wall (ClearOf), or where houses stand together, the nearest spot between or beside them.
Vector2 FreeSpot(ObstacleGrid g, Vector2 p, float pad)
{
    Vector2 q = ClearOf(g, p, pad + 0.01f);
    if (!InWall(g, q, pad)) return q;
    for (float r = 2; r <= 30; r += 2)
        for (int k = 0; k < 12; k++)
        {
            float a = k * MathF.Tau / 12;
            Vector2 s = p + new Vector2(MathF.Cos(a), MathF.Sin(a)) * r;
            if (!InWall(g, s, pad)) return s;
        }
    return q;
}
