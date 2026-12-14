// Which way a side's men at a ground point should expect the enemy from (clockwise from north): toward the enemy's territory, the nearer the more it counts.
float ThreatDir(HexMap m, float hm, ImmutableArray<int> territory, int side, Vector2 p)
{
    Vector2 sum = Vector2.Zero;
    for (int k = 0; k < 24; k++)
    {
        float a = k * MathF.Tau / 24;
        Vector2 dir = new Vector2(MathF.Sin(a), -MathF.Cos(a));
        for (int d = 3; d <= 60; d += 3)
        {
            Vector2 q = p + dir * d * hm;
            if (q.X < 0 || q.Y < 0 || q.X > m.W * hm || q.Y > m.H * hm * 0.8660254f) break;
            if (territory[HexAt(m, hm, q.X, q.Y)] != 1 - side) continue;
            sum += dir / d;
            break; // the nearest of it that way
        }
    }
    return sum.LengthSquared() < 1e-6f ? (side == 0 ? 0 : MathF.PI) : MathF.Atan2(sum.X, -sum.Y);
}
