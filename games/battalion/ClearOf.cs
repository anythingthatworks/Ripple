// Moves a ground point (x, z metres) out of any building or tree trunk standing there, with pad metres to spare, so bodies
// walk around trees and buildings instead of through them. Crowns (above head height) are not in the way.
Vector2 ClearOf(ObstacleGrid g, Vector2 p, float pad)
{
    if (g.GW == 0) return p;
    for (int pass = 0; pass < 2; pass++)
    {
        int i = (int)MathF.Floor(p.X / g.Cell), j = (int)MathF.Floor(p.Y / g.Cell);
        if (i < 0 || j < 0 || i >= g.GW || j >= g.GH) return p;
        bool moved = false;
        foreach (Obstacle o in g.Cells[j * g.GW + i])
        {
            if (o.Box)
            {
                float hx = o.R + pad, hz = o.HZ + pad;
                float dx = p.X - o.X, dz = p.Y - o.Z;
                if (MathF.Abs(dx) >= hx || MathF.Abs(dz) >= hz) continue;
                // out through the nearest side
                float ex = hx - MathF.Abs(dx), ez = hz - MathF.Abs(dz);
                p = ex < ez ? new Vector2(o.X + MathF.CopySign(hx, dx == 0 ? 1 : dx), p.Y) : new Vector2(p.X, o.Z + MathF.CopySign(hz, dz == 0 ? 1 : dz));
                moved = true;
            }
            else if (o.R < 1)
            {
                Vector2 d = p - new Vector2(o.X, o.Z);
                float r = o.R + pad;
                float len = d.Length();
                if (len >= r) continue;
                p = new Vector2(o.X, o.Z) + (len < 1e-3f ? new Vector2(r, 0) : d / len * r);
                moved = true;
            }
        }
        if (!moved) break;
    }
    return p;
}
