// Where along a→b (0..1) it enters the box of half-size h centred on the origin, or -1 (slab test).
float SegBox(Vector3 a, Vector3 b, Vector3 h)
{
    float t0 = 0, t1 = 1;
    Vector3 d = b - a;
    for (int k = 0; k < 3; k++)
    {
        float o = k == 0 ? a.X : k == 1 ? a.Y : a.Z;
        float v = k == 0 ? d.X : k == 1 ? d.Y : d.Z;
        float e = k == 0 ? h.X : k == 1 ? h.Y : h.Z;
        if (MathF.Abs(v) < 1e-6f)
        {
            if (o < -e || o > e) return -1;
            continue;
        }
        float ta = (-e - o) / v;
        float tb = (e - o) / v;
        if (ta > tb) (ta, tb) = (tb, ta);
        t0 = MathF.Max(t0, ta);
        t1 = MathF.Min(t1, tb);
        if (t0 > t1) return -1;
    }
    return t0;
}
