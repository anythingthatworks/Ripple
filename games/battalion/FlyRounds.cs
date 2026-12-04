// One frame of flight. Waiting rounds count down and go off (ArmRound; those are returned in Fired for clients). Flying
// rounds move dt under gravity and stop at the first thing they meet: the ground, a tree or building, or an enemy hit box
// (where it is drawn this far into the tick: f). Bullets and tank shells that hit a hit box become impacts; artillery shells
// become impacts wherever they land. A round past its life is dropped.
(ImmutableArray<Round> Flying, ImmutableArray<Impact> Hits, ImmutableArray<Round> Fired, long Seq) FlyRounds(HexMap m, float hm, float tickDt,
    ObstacleGrid obs, ImmutableArray<Round> rounds, ImmutableArray<Hitbox> boxes, float dt, float f, long seq)
{
    var next = ImmutableArray.CreateBuilder<Round>();
    var hits = ImmutableArray.CreateBuilder<Impact>();
    var fired = ImmutableArray.CreateBuilder<Round>();
    var g = new Vector3(0, -9.8f, 0);
    foreach (var round in rounds)
    {
        var r = round;
        if (r.Age < 0)
        {
            if (r.Age + dt < 0)
            {
                next.Add(r with { Age = r.Age + dt });
                continue;
            }
            if (ArmRound(r, m, hm, tickDt, obs, boxes, f) is not { } armed) continue;
            r = armed;
            fired.Add(r);
        }
        var a = r.P;
        var b = a + r.V * dt + g * (0.5f * dt * dt);
        var len = Vector3.Distance(a, b);
        var best = 2f;
        int unit = -1, body = -1;
        var solid = false;
        var n = Math.Max(1, (int)MathF.Ceiling(len / 8));
        for (var k = 1; k <= n; k++)
        {
            var q = Vector3.Lerp(a, b, k / (float)n);
            if (q.Y < GroundY(m, hm, q.X, q.Z))
            {
                best = (k - 0.5f) / n;
                solid = true;
                break;
            }
        }
        var wall = SegObstacle(obs, a, b);
        if (wall >= 0 && wall < best)
        {
            best = wall;
            solid = true;
        }
        var mid = (a + b) * 0.5f;
        var reach = len * 0.5f + 8;
        foreach (var h in boxes)
        {
            if (h.Side == r.Side) continue;
            var p = Vector3.Lerp(h.From, h.To, f);
            if (Vector3.DistanceSquared(p, mid) > reach * reach) continue;
            var t = SegHit(h.Kind, p, h.Yaw, a, b);
            if (t < 0 || t >= best) continue;
            best = t;
            unit = h.Unit;
            body = h.Body;
            solid = false;
        }
        if (best <= 1)
        {
            var at = Vector3.Lerp(a, b, best);
            if (r.Kind == "art") hits.Add(new Impact(++seq, r, -1, -1, at));
            else if (!solid) hits.Add(new Impact(++seq, r, unit, body, at));
            continue;
        }
        var age = r.Age + dt;
        if (age > r.Life || b.Y < -100) continue;
        next.Add(r with { P = b, V = r.V + g * dt, Age = age });
    }
    return (next.ToImmutable(), hits.ToImmutable(), fired.ToImmutable(), seq);
}
