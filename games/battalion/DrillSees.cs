// Whether a line across the ground (a to b) passes no killhouse wall.
bool DrillSees(ImmutableArray<DrillWall> walls, Vector2 a, Vector2 b)
{
    foreach (DrillWall w in walls)
    {
        Vector2 p = new Vector2(w.X0, w.Z0), q = new Vector2(w.X1, w.Z1);
        float Cross(Vector2 u, Vector2 v) => u.X * v.Y - u.Y * v.X;
        Vector2 r = b - a, s = q - p;
        float den = Cross(r, s);
        if (MathF.Abs(den) < 1e-6f) continue;
        float t = Cross(p - a, s) / den, u2 = Cross(p - a, r) / den;
        if (t > 0 && t < 1 && u2 >= -0.02f && u2 <= 1.02f) return false;
    }
    return true;
}
