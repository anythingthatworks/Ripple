// Ground height at (x, z) metres, as clients draw it (Terrain.HeightAt): hex levels blended over a
// grid of 5 m cells (whatever the hex size), plus the rolling hills (Hills) and the same small bumps (none on roads: RoadFlat). Rounds stop where they meet it.
float GroundY(HexMap m, float hm, float x, float z)
{
    float cell = 5f;
    int gw = (int)MathF.Ceiling(hm * (m.W + 0.5f) / cell) + 1;
    int gd = (int)MathF.Ceiling(hm * 0.8660254f * (m.H - 1) / cell) + 2;
    float fx = Math.Clamp(x / cell, 0, gw - 1.001f);
    float fz = Math.Clamp(z / cell, 0, gd - 1.001f);
    int i = (int)fx, j = (int)fz;
    float u = fx - i, v = fz - j;
    float G(int a, int b)
    {
        (float h, float hills) = SmoothGround(m, hm, a * cell, b * cell);
        return h + hills + GroundBump(a, b) * (1 - RoadFlat(m, hm, a * cell, b * cell));
    }
    float h00 = G(i, j), h10 = G(i + 1, j), h01 = G(i, j + 1), h11 = G(i + 1, j + 1);
    float top = h00 + (h10 - h00) * u;
    float bottom = h01 + (h11 - h01) * u;
    return top + (bottom - top) * v;
}
