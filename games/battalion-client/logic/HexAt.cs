// The hex whose centre is nearest to (x, z) metres.
int HexAt(WaterMap m, float x, float z)
{
    int r0 = (int)MathF.Round(z / (m.HexMeters * 0.8660254f));
    int best = 0; float bd = float.MaxValue;
    for (int r = r0 - 1; r <= r0 + 1; r++)
    {
        if (r < 0 || r >= m.H) continue;
        int c0 = (int)MathF.Round(x / m.HexMeters - 0.5f * (r & 1));
        for (int c = c0 - 1; c <= c0 + 1; c++)
        {
            if (c < 0 || c >= m.W) continue;
            int t = r * m.W + c;
            float d = Vector2.DistanceSquared(HexCenter(m, t), new Vector2(x, z));
            if (d < bd) { bd = d; best = t; }
        }
    }
    return best;
}
