// Where along a→b (0..1) it first meets a tree or building, or -1: the cells along its way, nearest first.
float SegObstacle(ObstacleGrid g, Vector3 a, Vector3 b)
{
    if (g.GW == 0) return -1;
    var best = -1f;
    var len = new Vector2(b.X - a.X, b.Z - a.Z).Length();
    var n = Math.Max(1, (int)MathF.Ceiling(len / (g.Cell * 0.5f)));
    var last = -1;
    for (var k = 0; k <= n; k++)
    {
        var q = Vector3.Lerp(a, b, k / (float)n);
        int i = (int)MathF.Floor(q.X / g.Cell), j = (int)MathF.Floor(q.Z / g.Cell);
        if (i < 0 || j < 0 || i >= g.GW || j >= g.GH) continue;
        var idx = j * g.GW + i;
        if (idx == last) continue;
        last = idx;
        foreach (var o in g.Cells[idx])
        {
            var t = o.Box
                ? SegBox(a - new Vector3(o.X, (o.Y0 + o.Y1) / 2, o.Z), b - new Vector3(o.X, (o.Y0 + o.Y1) / 2, o.Z), new Vector3(o.R, (o.Y1 - o.Y0) / 2, o.HZ))
                : SegCylinder(a, b, o);
            if (t >= 0 && (best < 0 || t < best)) best = t;
        }
        if (best >= 0 && best <= k / (float)n) break; // nothing further along can come first
    }
    return best;
}
