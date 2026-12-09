// How much a road flattens the ground at (x, z) metres: 1 within 7.5 m of a road's centre line (a road runs straight between
// linked hex centres), fading to 0 at 11 m, so roads carry no bumps. Only links from this hex, and between its neighbours
// (they run along its edge), can come that close. The client's Terrain does the same.
float RoadFlat(HexMap m, float hm, float x, float z)
{
    if (m.RoadEdges.Count == 0) return 0;
    int t = HexAt(m, hm, x, z);
    Vector2 p = new Vector2(x, z);
    float best = float.MaxValue;
    void Seg(int a, int b)
    {
        if (!m.RoadEdges.Contains((long)Math.Min(a, b) * m.N + Math.Max(a, b))) return;
        Vector2 pa = HexCenter(m, hm, a), pb = HexCenter(m, hm, b);
        Vector2 ab = pb - pa;
        float s = Math.Clamp(Vector2.Dot(p - pa, ab) / Math.Max(1e-6f, ab.LengthSquared()), 0, 1);
        best = Math.Min(best, Vector2.Distance(p, pa + ab * s));
    }
    ImmutableArray<int> nb = m.Nb[t];
    foreach (int n in nb) Seg(t, n);
    for (int i = 0; i < nb.Length; i++)
        for (int k = i + 1; k < nb.Length; k++)
            if (Hdist(m, nb[i], nb[k]) == 1) Seg(nb[i], nb[k]);
    float f = Math.Clamp((11 - best) / 3.5f, 0, 1);
    return f * f * (3 - 2 * f);
}
