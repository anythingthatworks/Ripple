// Where a squad standing at centre digs its trench, facing yaw: nine posts in a line across its front, 4 m apart with a slight zigzag, each as far forward or back (up
// to 14 m) as gives it the best view of the ground it has to cover, clear of buildings and trees, and not far out of line with the last one.
Dugout DigPlan(HexMap m, float hm, ObstacleGrid g, int tile, Vector2 centre, float yaw)
{
    Vector2 ahead = new Vector2(MathF.Sin(yaw), -MathF.Cos(yaw)), right = new Vector2(-ahead.Y, ahead.X);
    Vector3 Up(Vector2 p, float h) => new Vector3(p.X, GroundY(m, hm, p.X, p.Y) + h, p.Y);
    ImmutableArray<Vector2>.Builder posts = ImmutableArray.CreateBuilder<Vector2>();
    float last = 6;
    for (int i = -4; i <= 4; i++)
    {
        float top = float.MinValue, chosen = 0;
        Vector2 at = centre;
        for (float f = 14; f >= -8; f -= 2)
        {
            Vector2 p = centre + right * (i * 4) + ahead * (f + ((i & 1) == 0 ? 0 : 1.5f));
            if (InWall(g, p, 1.3f) || Vector2.Distance(ClearOf(g, p, 1), p) > 0.01f || posts.Any(q => Vector2.Distance(p, q) < 2.5f)) continue;
            float score = -MathF.Abs(f - 6) * 0.1f - MathF.Abs(f - last) * 0.2f;
            foreach (float a in new[] { -0.6f, -0.3f, 0f, 0.3f, 0.6f })
                foreach (float far in new[] { 60f, 250f })
                {
                    Vector2 q = p + new Vector2(MathF.Sin(yaw + a), -MathF.Cos(yaw + a)) * far;
                    if (ClearShot(m, hm, g, Up(p, 0.4f), Up(q, 1.2f))) score += a == 0 ? 1.2f : 0.8f;
                }
            if (score > top) (top, chosen, at) = (score, f, p);
        }
        if (top == float.MinValue) continue;
        last = chosen;
        posts.Add(at);
    }
    if (posts.Count == 0) posts.Add(FreeSpot(g, centre, 1.3f));
    bool Open(Vector2 a, Vector2 b)
    {
        float len = Vector2.Distance(a, b);
        if (len > 10) return false;
        for (float s = 0.5f; s < len; s += 0.5f)
        {
            Vector2 p = Vector2.Lerp(a, b, s / len);
            if (InWall(g, p, 1.1f) || Vector2.Distance(ClearOf(g, p, 0.8f), p) > 0.01f) return false;
        }
        return true;
    }
    return new Dugout(tile, yaw, 0, posts.ToImmutable(), Enumerable.Range(0, posts.Count).Select(i => i + 1 < posts.Count && Open(posts[i], posts[i + 1])).ToImmutableArray());
}
