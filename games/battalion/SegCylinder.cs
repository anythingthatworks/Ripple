// Where along a→b (0..1) it enters an upright cylinder obstacle, or -1.
float SegCylinder(Vector3 a, Vector3 b, Obstacle o)
{
    float dx = b.X - a.X, dz = b.Z - a.Z, fx = a.X - o.X, fz = a.Z - o.Z;
    float qa = dx * dx + dz * dz;
    float qb = 2 * (fx * dx + fz * dz);
    float qc = fx * fx + fz * fz - o.R * o.R;
    float t0, t1;
    if (qa < 1e-9f)
    {
        if (qc > 0) return -1;
        (t0, t1) = (0f, 1f);
    }
    else
    {
        float disc = qb * qb - 4 * qa * qc;
        if (disc < 0) return -1;
        float sq = MathF.Sqrt(disc);
        t0 = (-qb - sq) / (2 * qa);
        t1 = (-qb + sq) / (2 * qa);
    }
    float dy = b.Y - a.Y;
    if (MathF.Abs(dy) < 1e-6f)
    {
        if (a.Y < o.Y0 || a.Y > o.Y1) return -1;
    }
    else
    {
        float u0 = (o.Y0 - a.Y) / dy;
        float u1 = (o.Y1 - a.Y) / dy;
        if (u0 > u1) (u0, u1) = (u1, u0);
        t0 = MathF.Max(t0, u0);
        t1 = MathF.Min(t1, u1);
    }
    t0 = MathF.Max(t0, 0);
    t1 = MathF.Min(t1, 1);
    return t0 <= t1 ? t0 : -1;
}
