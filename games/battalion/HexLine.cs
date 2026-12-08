// The hexes on the straight line from a to b (both included).
int[] HexLine(HexMap m, int a, int b)
{
    int n = Hdist(m, a, b);
    int[] o = new int[n + 1];
    o[0] = a;
    if (n == 0) return o;
    double ax = m.Cx[a] + 1e-6, az = m.Cz[a] + 1e-6, bx = m.Cx[b] + 1e-6, bz = m.Cz[b] + 1e-6;
    for (int i = 1; i <= n; i++)
    {
        double t = (double)i / n;
        double x = ax + (bx - ax) * t;
        double z = az + (bz - az) * t;
        double y = -x - z;
        double rx = Math.Round(x);
        double ry = Math.Round(y);
        double rz = Math.Round(z);
        double ddx = Math.Abs(rx - x);
        double ddy = Math.Abs(ry - y);
        double ddz = Math.Abs(rz - z);
        if (ddx > ddy && ddx > ddz) rx = -ry - rz;
        else if (ddy > ddz) ry = -rx - rz;
        else rz = -rx - ry;
        o[i] = CubeIdx(m.W, m.H, (int)rx, (int)rz);
    }
    return o;
}
