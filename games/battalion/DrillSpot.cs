// A hex near the start for a practice area: open (no forest, water, road or town), from near to far m from the start, as near as it can be and beside the
// start rather than toward the enemy, and not within keep m of the given points.
int DrillSpot(HexMap m, float hm, int start, Vector2[] avoid, float near, float far, float keep)
{
    Vector2 s = HexCenter(m, hm, start);
    int best = -1;
    float bestScore = float.MaxValue;
    foreach (int t in InRadius(m, start, 4))
    {
        if (m.Forest[t] || m.River[t] || m.Lake[t] || m.Road[t] || m.Feat[t] != Feature.None) continue;
        Vector2 p = HexCenter(m, hm, t);
        float d = Vector2.Distance(p, s);
        if (d < near || d > far || avoid.Any(a => Vector2.Distance(a, p) < keep)) continue;
        float score = d + MathF.Abs(p.Y - s.Y) * 0.5f; // the nearest, beside the start rather than ahead or behind
        if (score < bestScore) { bestScore = score; best = t; }
    }
    return best;
}
