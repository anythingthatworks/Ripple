// Ground height at (x, z) metres, as clients draw it (Terrain.HeightAt): between the corners of its 5 m cell (Map.Heights: hex levels blended,
// plus the rolling hills (Hills) and the same small bumps, none on roads: RoadFlat). Rounds stop where they meet it.
float GroundY(HexMap m, float hm, float x, float z)
{
    (int gw, int gd) = GroundGrid(m, hm);
    float fx = Math.Clamp(x / 5, 0, gw - 1.001f);
    float fz = Math.Clamp(z / 5, 0, gd - 1.001f);
    int i = (int)fx, j = (int)fz;
    float u = fx - i, v = fz - j;
    int at = i * gd + j;
    float top = m.Heights[at] + (m.Heights[at + gd] - m.Heights[at]) * u;
    float bottom = m.Heights[at + 1] + (m.Heights[at + gd + 1] - m.Heights[at + 1]) * u;
    return top + (bottom - top) * v;
}
