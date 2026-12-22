// A soldier's cover from the enemy at foe (metres): of the tree trunks and building corners within 20 m of his place (slot),
// the nearest that hides him and that he can fire past by stepping out on one side. None: he fires from his place, as low as he can
// and still see over the ground (a rocket man at least crouches); with no shot from there either, he just hides. taken: where others of his squad already are.
CoverSpot FindCover(HexMap m, float hm, ObstacleGrid g, Vector2 slot, Vector3 foe, int id, bool rocket, System.Collections.Generic.List<Vector2> taken)
{
    const float Look = 20;
    Vector2 f2 = new Vector2(foe.X, foe.Z);
    Vector3 Up(Vector2 p, float h) => new Vector3(p.X, GroundY(m, hm, p.X, p.Y) + h, p.Y);
    System.Collections.Generic.List<(float D, Vector2 Hide, Vector2 Peek, bool Wall)> spots = new System.Collections.Generic.List<(float D, Vector2 Hide, Vector2 Peek, bool Wall)>();
    int i0 = Math.Max(0, (int)((slot.X - Look) / g.Cell)), i1 = Math.Min(g.GW - 1, (int)((slot.X + Look) / g.Cell));
    int j0 = Math.Max(0, (int)((slot.Y - Look) / g.Cell)), j1 = Math.Min(g.GH - 1, (int)((slot.Y + Look) / g.Cell));
    for (int j = j0; j <= j1; j++)
        for (int i = i0; i <= i1; i++)
            foreach (Obstacle o in g.Cells[j * g.GW + i])
            {
                if (!o.Box && o.R >= 0.6f) continue; // a crown, overhead
                Vector2 c = new Vector2(o.X, o.Z);
                Vector2 e = f2 - c;
                if (e.LengthSquared() < 1) continue;
                e = Vector2.Normalize(e);
                Vector2 across = new Vector2(-e.Y, e.X);
                foreach (int s in (id & 1) == 0 ? new[] { 1, -1 } : new[] { -1, 1 })
                {
                    Vector2 hide, peek;
                    if (o.Box)
                    {
                        // the corner furthest to that side as the enemy sees it (of two in line, the back one)
                        Vector2 corner = new[] { new Vector2(o.R, o.HZ), new Vector2(o.R, -o.HZ), new Vector2(-o.R, o.HZ), new Vector2(-o.R, -o.HZ) }
                            .Select(q => ObsWorld(o, q) - c).MaxBy(q => Vector2.Dot(q, across) * s - Vector2.Dot(q, e) * 0.25f);
                        hide = ClearOf(g, c + corner - across * s * 0.9f - e * 0.9f, 0.5f);
                        peek = c + corner + across * s * 0.6f - e * 0.4f;
                    }
                    else
                    {
                        hide = c - e * (o.R + 0.5f);
                        peek = hide + across * s * (o.R + 0.5f);
                    }
                    if (InWall(g, hide, 0.3f) || InWall(g, peek, 0.3f)) continue; // the next house is there
                    float d = Vector2.Distance(hide, slot);
                    if (d <= Look && !taken.Any(t => Vector2.DistanceSquared(t, hide) < 1)) spots.Add((d, hide, peek, o.Box));
                }
            }
    foreach ((float _, Vector2 hide, Vector2 peek, bool wall) in spots.OrderBy(s => s.D).Take(8))
    {
        if (!ClearShot(m, hm, g, Up(peek, EyeUp(1)), foe))
        {
            if (!ClearShot(m, hm, g, Up(peek, EyeUp(0)), foe)) continue;
            if (SegObstacle(g, Up(hide, 0.9f), foe) < 0) continue;
            return new CoverSpot(hide, peek, 1, 0, slot, f2);
        }
        if (SegObstacle(g, Up(hide, 0.9f), foe) < 0) continue;
        return new CoverSpot(hide, peek, wall && (id & 2) != 0 ? 0 : 1, wall && (id & 2) != 0 ? 0 : 1, slot, f2);
    }
    int free = !rocket && ClearShot(m, hm, g, Up(slot, EyeUp(2)), foe) ? 2 : ClearShot(m, hm, g, Up(slot, EyeUp(1)), foe) ? 1 : ClearShot(m, hm, g, Up(slot, EyeUp(0)), foe) ? 0 : -1;
    if (free < 0) // no shot from here anyhow: at least out of sight
        foreach ((float _, Vector2 hide, Vector2 peek, bool _) in spots.OrderBy(s => s.D).Take(4))
            if (SegObstacle(g, Up(hide, 0.9f), foe) >= 0) return new CoverSpot(hide, peek, 1, 1, slot, f2);
    int down = rocket ? 1 : 2; // down until there is something to fire at
    return new CoverSpot(slot, slot, down, free < 0 ? down : free, slot, f2);
}
