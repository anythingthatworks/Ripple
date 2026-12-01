// Every hex within r of t (t included).
int[] InRadius(HexMap m, int t, int r)
{
    if (t < 0) return [];
    var b = ImmutableArray.CreateBuilder<int>();
    var x0 = m.Cx[t];
    var z0 = m.Cz[t];
    for (var dx = -r; dx <= r; dx++)
        for (var dz = Math.Max(-r, -dx - r); dz <= Math.Min(r, -dx + r); dz++)
        {
            var j = CubeIdx(m.W, m.H, x0 + dx, z0 + dz);
            if (j >= 0) b.Add(j);
        }
    return b.ToArray();
}
