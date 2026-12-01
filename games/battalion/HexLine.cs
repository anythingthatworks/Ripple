// The hexes on the straight line from a to b (both included).
int[] HexLine(HexMap m, int a, int b)
{
    var n = Hdist(m, a, b);
    var o = new int[n + 1];
    o[0] = a;
    if (n == 0) return o;
    double ax = m.Cx[a] + 1e-6, az = m.Cz[a] + 1e-6, bx = m.Cx[b] + 1e-6, bz = m.Cz[b] + 1e-6;
    for (var i = 1; i <= n; i++)
    {
        var t = (double)i / n;
        var x = ax + (bx - ax) * t;
        var z = az + (bz - az) * t;
        var y = -x - z;
        var rx = Math.Round(x);
        var ry = Math.Round(y);
        var rz = Math.Round(z);
        var ddx = Math.Abs(rx - x);
        var ddy = Math.Abs(ry - y);
        var ddz = Math.Abs(rz - z);
        if (ddx > ddy && ddx > ddz) rx = -ry - rz;
        else if (ddy > ddz) ry = -rx - rz;
        else rz = -rx - ry;
        o[i] = CubeIdx(m.W, m.H, (int)rx, (int)rz);
    }
    return o;
}
