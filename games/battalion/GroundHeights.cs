// The ground height at every corner of the 5 m cells clients draw (column after column, GroundY's gw × gd): hex levels, rolling hills and bumps. Worked out once for a map, as
// everything that flies or walks asks for it all the time.
ImmutableArray<float> GroundHeights(HexMap m, float hm)
{
    if (m.N == 0) return ImmutableArray<float>.Empty;
    (int gw, int gd) = GroundGrid(m, hm);
    float[] h = new float[gw * gd];
    for (int a = 0; a < gw; a++)
        for (int b = 0; b < gd; b++)
        {
            (float y, float hills) = SmoothGround(m, hm, a * 5f, b * 5f);
            h[a * gd + b] = y + hills + GroundBump(a, b) * (1 - RoadFlat(m, hm, a * 5f, b * 5f));
        }
    return [.. h];
}
