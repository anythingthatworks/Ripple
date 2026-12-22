// One frame of flight. Waiting rounds count down and go off (ArmRound; those are returned in Fired for clients); one that cannot yet (its man is
// behind cover, its turret still turning) tries again every 0.3 s for a few seconds, then is not fired. Flying
// rounds move dt (bolts straight, rockets and shells under gravity) and stop at the first thing they meet: the ground, a tree or building, the edge of a man's trench (HitsLip), or an enemy hit box
// (where it is drawn this far into the tick: f). Bullets and tank shells that hit a hit box become impacts; shells and rockets
// burst wherever they land, and a round that goes within 3 m of an enemy without hitting him makes one too (it keeps his squad down). A round past its life is dropped.
(ImmutableArray<Round> Flying, ImmutableArray<Impact> Hits, ImmutableArray<Round> Fired, long Seq) FlyRounds(HexMap m, float hm, float tickDt,
    ObstacleGrid obs, ImmutableArray<Round> rounds, ImmutableArray<Hitbox> boxes, float dt, float f, long seq)
{
    ImmutableArray<Round>.Builder next = ImmutableArray.CreateBuilder<Round>();
    ImmutableArray<Impact>.Builder hits = ImmutableArray.CreateBuilder<Impact>();
    ImmutableArray<Round>.Builder fired = ImmutableArray.CreateBuilder<Round>();
    Vector3 g = new Vector3(0, -9.8f, 0);
    HitIndex ix = IndexHits(boxes, f);
    foreach (Round round in rounds)
    {
        Round r = round;
        if (r.Age < 0)
        {
            if (r.Age + dt < 0)
            {
                next.Add(r with { Age = r.Age + dt });
                continue;
            }
            if (ArmRound(r, m, hm, tickDt, obs, ix, f) is not { } armed)
            {
                float most = r.Kind switch { "art" => 12f, "tank" => 5f, "rocket" => 6f, _ => 2f };
                if (r.Held < most) next.Add(r with { Age = -0.3f, Held = r.Held + 0.3f });
                continue;
            }
            r = armed;
            fired.Add(r);
        }
        Vector3 fall = IsBolt(r.Kind) ? Vector3.Zero : g; // bolts fly straight
        Vector3 a = r.P;
        Vector3 b = a + r.V * dt + fall * (0.5f * dt * dt);
        float len = Vector3.Distance(a, b);
        float best = 2f;
        int unit = -1, body = -1;
        bool solid = false;
        int passed = -1; // a unit it went close by
        int n = Math.Max(1, (int)MathF.Ceiling(len / 8));
        for (int k = 1; k <= n; k++)
        {
            Vector3 q = Vector3.Lerp(a, b, k / (float)n);
            if (q.Y < GroundY(m, hm, q.X, q.Z))
            {
                best = (k - 0.5f) / n;
                solid = true;
                break;
            }
        }
        float wall = SegObstacle(obs, a, b);
        if (wall >= 0 && wall < best)
        {
            best = wall;
            solid = true;
        }
        Vector3 mid = (a + b) * 0.5f;
        float reach = len * 0.5f + 8;
        int x0 = (int)MathF.Floor((MathF.Min(a.X, b.X) - 8) / 100), x1 = (int)MathF.Floor((MathF.Max(a.X, b.X) + 8) / 100);
        int z0 = (int)MathF.Floor((MathF.Min(a.Z, b.Z) - 8) / 100), z1 = (int)MathF.Floor((MathF.Max(a.Z, b.Z) + 8) / 100);
        for (int x = x0; x <= x1; x++)
            for (int z = z0; z <= z1; z++)
            {
                if (!ix.Cells.TryGetValue((x, z), out System.Collections.Generic.List<(Hitbox Box, Vector3 P)> cell)) continue;
                foreach ((Hitbox h, Vector3 p) in cell)
                {
                    if (h.Side == r.Side) continue;
                    if (Vector3.DistanceSquared(p, mid) > reach * reach) continue;
                    if (h.Unit != r.Near && passed < 0 && h.Kind != UnitType.Player && NearPath(a, b, p) < 3) passed = h.Unit;
                    float t = h.Body == -3 ? ShieldHit(p, h.Yaw, a, b) : SegHit(h.Kind, p, h.Yaw, a, b, h.Stance);
                    if (t < 0 || t >= best) continue;
                    best = t;
                    if (h.Body == -3)
                    {
                        // on a shield: it stops there, harmless
                        (unit, body, solid) = (-1, -1, true);
                        continue;
                    }
                    if (HitsLip(m, hm, p, a, b, t))
                    {
                        // into the edge of his trench
                        (unit, body, solid) = (-1, -1, true);
                        continue;
                    }
                    unit = h.Unit;
                    body = h.Body;
                    solid = false;
                }
            }
        if (passed >= 0 && passed != unit)
        {
            hits.Add(new Impact(++seq, r, passed, -2, a));
            r = r with { Near = passed };
        }
        if (best <= 1)
        {
            Vector3 at = Vector3.Lerp(a, b, best);
            if (r.Kind == "art" || (solid && r.Kind != "rifle")) hits.Add(new Impact(++seq, r, -1, -1, at));
            else if (!solid) hits.Add(new Impact(++seq, r, unit, body, at));
            continue;
        }
        float age = r.Age + dt;
        if (age > r.Life || b.Y < -100) continue;
        next.Add(r with { P = b, V = r.V + fall * dt, Age = age });
    }
    return (next.ToImmutable(), hits.ToImmutable(), fired.ToImmutable(), seq);
}
