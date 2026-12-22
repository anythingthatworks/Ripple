// Whether a ground point is inside a building, or within pad metres of one.
bool InWall(ObstacleGrid g, Vector2 p, float pad)
{
    int i0 = Math.Max(0, (int)((p.X - pad) / g.Cell)), i1 = Math.Min(g.GW - 1, (int)((p.X + pad) / g.Cell));
    int j0 = Math.Max(0, (int)((p.Y - pad) / g.Cell)), j1 = Math.Min(g.GH - 1, (int)((p.Y + pad) / g.Cell));
    for (int j = j0; j <= j1; j++)
        for (int i = i0; i <= i1; i++)
            foreach (Obstacle o in g.Cells[j * g.GW + i])
                if (o.Box && MathF.Abs(ObsLocal(o, p).X) < o.R + pad && MathF.Abs(ObsLocal(o, p).Y) < o.HZ + pad) return true;
    return false;
}
