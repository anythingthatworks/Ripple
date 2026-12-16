// A hex near the start for a practice area: open (no forest, water, road or town), 70 to 170 m from the start, beside it (east first) rather than toward the enemy,
// and not within 90 m of the given points.
int DrillSpot(HexMap m, float hm, int start, Vector2[] avoid)
{
    Vector2 s = HexCenter(m, hm, start);
    int best = -1;
    float bestScore = float.MaxValue;
    foreach (int t in InRadius(m, start, 4))
    {
        if (m.Forest[t] || m.River[t] || m.Lake[t] || m.Road[t] || m.Feat[t] != Feature.None) continue;
        Vector2 p = HexCenter(m, hm, t);
        float d = Vector2.Distance(p, s);
        if (d < 70 || d > 170 || avoid.Any(a => Vector2.Distance(a, p) < 90)) continue;
        float score = -MathF.Abs(p.X - s.X) + MathF.Abs(p.Y - s.Y) * 1.5f + d * 0.2f - (p.X > s.X ? 20 : 0); // beside the start, not toward the enemy; east first
        if (score < bestScore) { bestScore = score; best = t; }
    }
    return best;
}
