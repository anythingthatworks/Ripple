// How far below the ground a man at p stands because of a trench there: its full depth within half a metre of its line, up its wall over the next half.
float TrenchDrop(Dugout t, Vector2 p)
{
    if (t.Stage == 0) return 0;
    float best = float.MaxValue;
    for (int i = 0; i < t.Posts.Length; i++)
    {
        Vector2 a = t.Posts[i], d = t.Joined[i] ? t.Posts[i + 1] - a : Vector2.Zero;
        float s = d.LengthSquared() < 1e-6f ? 0 : Math.Clamp(Vector2.Dot(p - a, d) / d.LengthSquared(), 0, 1);
        best = MathF.Min(best, Vector2.DistanceSquared(p, a + d * s));
    }
    return TrenchDepth(t.Stage) * Math.Clamp((1 - MathF.Sqrt(best)) * 2, 0, 1);
}
