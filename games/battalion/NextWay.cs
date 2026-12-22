// The way on foot or on tracks from one ground point to another around the buildings in between, keeping pad metres off their walls: the next point to make straight for (to
// itself when nothing is in the way), and how far it is in all. The shortest way round their corners; with none, he stays where he is.
(Vector2 Way, float Left) NextWay(ObstacleGrid g, Vector2 from, Vector2 to, float pad)
{
    float straight = Vector2.Distance(from, to);
    if (g.GW == 0 || straight < 0.01f) return (to, straight);
    System.Collections.Generic.List<Obstacle> walls = new System.Collections.Generic.List<Obstacle>();
    void Gather(float wide)
    {
        walls.Clear();
        int i0 = Math.Max(0, (int)((MathF.Min(from.X, to.X) - wide) / g.Cell)), i1 = Math.Min(g.GW - 1, (int)((MathF.Max(from.X, to.X) + wide) / g.Cell));
        int j0 = Math.Max(0, (int)((MathF.Min(from.Y, to.Y) - wide) / g.Cell)), j1 = Math.Min(g.GH - 1, (int)((MathF.Max(from.Y, to.Y) + wide) / g.Cell));
        for (int j = j0; j <= j1; j++)
            for (int i = i0; i <= i1; i++)
                foreach (Obstacle o in g.Cells[j * g.GW + i])
                    if (o.Box && !walls.Contains(o)) walls.Add(o);
    }
    bool Blocked(Vector2 a, Vector2 b)
    {
        Vector2 d = b - a;
        foreach (Obstacle o in walls)
        {
            float t0 = 0, t1 = 1;
            bool miss = false;
            Vector2 la = ObsLocal(o, a), ld = ObsLocal(o, b) - la;
            for (int k = 0; k < 2 && !miss; k++)
            {
                float s = k == 0 ? la.X : la.Y, v = k == 0 ? ld.X : ld.Y, h = (k == 0 ? o.R : o.HZ) + pad;
                if (MathF.Abs(v) < 1e-5f) { miss = MathF.Abs(s) >= h; continue; }
                float u0 = (-h - s) / v, u1 = (h - s) / v;
                t0 = MathF.Max(t0, MathF.Min(u0, u1));
                t1 = MathF.Min(t1, MathF.Max(u0, u1));
                miss = t0 >= t1;
            }
            if (!miss) return true;
        }
        return false;
    }
    Gather(pad);
    if (walls.Count == 0 || !Blocked(from, to)) return (to, straight);
    Vector2 start = from;
    if (InWall(g, from, pad))
    {
        // too close to a wall to start with: out from it first
        start = FreeSpot(g, from, pad + 0.05f);
        if (Vector2.Distance(start, from) > 0.3f) return (start, straight);
    }
    Gather(40);
    System.Collections.Generic.List<Vector2> at = new System.Collections.Generic.List<Vector2> { to };
    foreach (Obstacle o in walls)
        for (int k = 0; k < 4; k++)
        {
            Vector2 c = ObsWorld(o, new Vector2(((k & 1) == 0 ? -1 : 1) * (o.R + pad + 0.2f), ((k & 2) == 0 ? -1 : 1) * (o.HZ + pad + 0.2f)));
            if (!InWall(g, c, pad)) at.Add(c);
        }
    // from the goal back, nearest first, until a corner in sight of the start cannot be bettered
    float[] far = new float[at.Count];
    bool[] done = new bool[at.Count];
    Array.Fill(far, float.MaxValue);
    far[0] = 0;
    float best = float.MaxValue;
    Vector2 way = from;
    while (true)
    {
        int next = -1;
        for (int k = 0; k < at.Count; k++) if (!done[k] && far[k] < float.MaxValue && (next < 0 || far[k] < far[next])) next = k;
        if (next < 0 || far[next] >= best) break;
        done[next] = true;
        float all = far[next] + Vector2.Distance(start, at[next]);
        if (all < best && Vector2.Distance(start, at[next]) > 0.05f && !Blocked(start, at[next])) { best = all; way = at[next]; }
        for (int k = 0; k < at.Count; k++)
        {
            float d = far[next] + Vector2.Distance(at[next], at[k]);
            if (!done[k] && d < far[k] && d < best && !Blocked(at[next], at[k])) far[k] = d;
        }
    }
    return (way, best < float.MaxValue ? best : 0);
}
