// The hexes within r of a that a unit there sees, as Los decides it (forests block what lies beyond them, hills block when
// they rise above the sight line), found by walking one ray to every hex of the ring at r and keeping the steepest rise
// so far: a hex is seen when its sight line is at least as steep, and no forest came before it. Far cheaper than a line
// to every hex once sight reaches 20 hexes; a hex seen along any ray counts.
int[] VisibleFrom(World w, int a, int r)
{
    HexMap m = w.M;
    float eye = w.C.EyeHeight;
    float ha = m.Elev[a] + eye;
    bool[] seen = new bool[m.N];
    ImmutableArray<int>.Builder outp = ImmutableArray.CreateBuilder<int>();
    seen[a] = true;
    outp.Add(a);
    int ax = m.Cx[a], az = m.Cz[a];
    // the ring at r: start r steps out along one direction, then walk r steps along each of the six sides
    int[][] dirs = [[1, 0], [1, -1], [0, -1], [-1, 0], [-1, 1], [0, 1]];
    int rx = ax - r, rz = az + r; // r steps along direction 4 (-1, +1)
    for (int side = 0; side < 6; side++)
        for (int step = 0; step < r; step++)
        {
            float maxSlope = float.NegativeInfinity;
            double bx = rx + 1e-6, bz = rz + 1e-6, sx = ax + 1e-6, sz = az + 1e-6;
            for (int k = 1; k <= r; k++)
            {
                double t = (double)k / r;
                double x = sx + (bx - sx) * t, z = sz + (bz - sz) * t, y = -x - z;
                double qx = Math.Round(x), qy = Math.Round(y), qz = Math.Round(z);
                double dx = Math.Abs(qx - x), dy = Math.Abs(qy - y), dz = Math.Abs(qz - z);
                if (dx > dy && dx > dz) qx = -qy - qz; else if (dy > dz) qy = -qx - qz; else qz = -qx - qy;
                int h = CubeIdx(m.W, m.H, (int)qx, (int)qz);
                if (h < 0) break;
                float slope = (m.Elev[h] + eye - ha) / k;
                if (slope >= maxSlope && !seen[h]) { seen[h] = true; outp.Add(h); }
                if (w.Forest[h]) break;
                maxSlope = Math.Max(maxSlope, (m.Elev[h] - ha) / k);
            }
            rx += dirs[side][0];
            rz += dirs[side][1];
        }
    return outp.ToArray();
}
