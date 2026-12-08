// Every hex within r of t (t included).
int[] InRadius(HexMap m, int t, int r)
{
    if (t < 0) return [];
    ImmutableArray<int>.Builder b = ImmutableArray.CreateBuilder<int>();
    int x0 = m.Cx[t];
    int z0 = m.Cz[t];
    for (int dx = -r; dx <= r; dx++)
        for (int dz = Math.Max(-r, -dx - r); dz <= Math.Min(r, -dx + r); dz++)
        {
            int j = CubeIdx(m.W, m.H, x0 + dx, z0 + dz);
            if (j >= 0) b.Add(j);
        }
    return b.ToArray();
}
