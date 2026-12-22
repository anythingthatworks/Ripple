// The houses of the towns, lining both sides of every street (TownStreets) and facing it: their fronts 5.5 m from its middle (the street is
// 8 m wide), from 9 m past a crossing to 7 m short of the next, side by side with a metre or few between them and now and then a gap. A house is
// left out where it would stand within 4.6 m of the middle of any street or main road, overlap a house already placed, stand outside the towns, or
// stand on ground sloping over 1.6 m across it. The client's Terrain builds the same houses (with H01 and its own heights).
ImmutableArray<House> TownHouses(HexMap m, float hm)
{
    ImmutableArray<House>.Builder all = ImmutableArray.CreateBuilder<House>();
    if (m.N == 0) return all.ToImmutable();
    ImmutableArray<(int A, int B)> streets = TownStreets(m);
    // what a house must keep off: the streets, and the main roads near the towns
    System.Collections.Generic.List<(Vector2 P, Vector2 Q)> keepOff = new System.Collections.Generic.List<(Vector2 P, Vector2 Q)>();
    foreach ((int a, int b) in streets) keepOff.Add((HexCenter(m, hm, a), HexCenter(m, hm, b)));
    foreach (long k in m.RoadEdges)
    {
        int a = (int)(k / m.N), b = (int)(k % m.N);
        bool near = m.Feat[a] == Feature.City || m.Feat[b] == Feature.City || m.Nb[a].Any(n => m.Feat[n] == Feature.City) || m.Nb[b].Any(n => m.Feat[n] == Feature.City);
        if (near) keepOff.Add((HexCenter(m, hm, a), HexCenter(m, hm, b)));
    }
    float SegDist(Vector2 p, Vector2 a, Vector2 b)
    {
        Vector2 ab = b - a;
        float s = Math.Clamp(Vector2.Dot(p - a, ab) / Math.Max(1e-6f, ab.LengthSquared()), 0, 1);
        return Vector2.Distance(p, a + ab * s);
    }
    Vector2[] Samples(Vector2 c, Vector2 ux, float hw, float hd)
    {
        Vector2 uz = new Vector2(-ux.Y, ux.X);
        return [c, c + ux * hw + uz * hd, c + ux * hw - uz * hd, c - ux * hw + uz * hd, c - ux * hw - uz * hd, c + ux * hw, c - ux * hw, c + uz * hd, c - uz * hd];
    }
    bool Inside(House h, Vector2 p, float pad)
    {
        float dx = p.X - h.X, dz = p.Y - h.Z;
        return MathF.Abs(dx * h.Cos + dz * h.Sin) < h.W / 2 + pad && MathF.Abs(-dx * h.Sin + dz * h.Cos) < h.D / 2 + pad;
    }
    foreach ((int a, int b) in streets)
    {
        Vector2 pa = HexCenter(m, hm, a), pb = HexCenter(m, hm, b);
        float len = Vector2.Distance(pa, pb);
        Vector2 u = (pb - pa) / len, nrm = new Vector2(-u.Y, u.X);
        for (int side = 0; side < 2; side++)
        {
            float sgn = side == 0 ? 1 : -1;
            Vector2 ux = u * sgn; // the house's own X: so that its own +Z (back) points away from the street
            float s = 9;
            for (int k = 0; k < 12 && s < len - 7; k++)
            {
                int seed = a * 7919 + b * 104729 + side * 31 + k * 131;
                float w = 8.5f + Scatter01(seed, 2) * 3.5f, d = 7.5f + Scatter01(seed, 3) * 3;
                if (s + w > len - 7) break;
                if (Scatter01(seed, 1) < 0.12f) { s += 6; continue; } // a gap
                Vector2 c = pa + u * (s + w / 2) + nrm * sgn * (5.5f + d / 2);
                Vector2[] pts = Samples(c, ux, w / 2, d / 2);
                bool ok = m.Feat[HexAt(m, hm, c.X, c.Y)] == Feature.City;
                if (ok) foreach (Vector2 p in pts) if (keepOff.Any(r => SegDist(p, r.P, r.Q) < 4.6f)) { ok = false; break; }
                if (ok)
                    foreach (House o in all)
                    {
                        if (Vector2.DistanceSquared(new Vector2(o.X, o.Z), c) > 900) continue;
                        if (pts.Any(p => Inside(o, p, 0.8f)) || Samples(new Vector2(o.X, o.Z), new Vector2(o.Cos, o.Sin), o.W / 2, o.D / 2).Any(p => MathF.Abs(Vector2.Dot(p - c, ux)) < w / 2 + 0.8f && MathF.Abs(Vector2.Dot(p - c, new Vector2(-ux.Y, ux.X))) < d / 2 + 0.8f)) { ok = false; break; }
                    }
                float top = float.MinValue, low = float.MaxValue;
                if (ok)
                    for (int q = 0; q < 5; q++)
                    {
                        float g = GroundY(m, hm, pts[q].X, pts[q].Y);
                        top = MathF.Max(top, g);
                        low = MathF.Min(low, g);
                    }
                if (!ok || top - low > 1.6f) { s += 3; continue; }
                all.Add(new House(c.X, c.Y, w, d, Scatter01(seed, 5) < 0.45f ? 2 : 1, ux.X, ux.Y, top + 0.15f, low - 0.5f, seed));
                s += w + 1 + Scatter01(seed, 6) * 3;
            }
        }
    }
    return all.ToImmutable();
}
