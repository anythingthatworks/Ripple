// One frame of flight: every round moves dt under gravity and stops at the first thing it meets along the way, the ground or
// an enemy hit box (where it is drawn this far into the tick: f). Bullets and tank shells that hit a hit box become impacts;
// artillery shells become impacts wherever they land. A round past its life is dropped.
(ImmutableArray<Round> Flying, ImmutableArray<Impact> Hits, long Seq) FlyRounds(HexMap m, float hm, ImmutableArray<Round> rounds,
    ImmutableArray<Hitbox> boxes, float dt, float f, long seq)
{
    var next = ImmutableArray.CreateBuilder<Round>();
    var hits = ImmutableArray.CreateBuilder<Impact>();
    var g = new Vector3(0, -9.8f, 0);
    foreach (var r in rounds)
    {
        var a = r.P;
        var b = a + r.V * dt + g * (0.5f * dt * dt);
        var len = Vector3.Distance(a, b);
        var best = 2f;
        int unit = -1, body = -1;
        var ground = false;
        var n = Math.Max(1, (int)MathF.Ceiling(len / 8));
        for (var k = 1; k <= n; k++)
        {
            var q = Vector3.Lerp(a, b, k / (float)n);
            if (q.Y < GroundY(m, hm, q.X, q.Z))
            {
                best = (k - 0.5f) / n;
                ground = true;
                break;
            }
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
            ground = false;
        }
        if (best <= 1)
        {
            var at = Vector3.Lerp(a, b, best);
            if (r.Kind == "art") hits.Add(new Impact(++seq, r, -1, -1, at));
            else if (!ground) hits.Add(new Impact(++seq, r, unit, body, at));
            continue;
        }
        var age = r.Age + dt;
        if (age > r.Life || b.Y < -100) continue;
        next.Add(r with { P = b, V = r.V + g * dt, Age = age });
    }
    return (next.ToImmutable(), hits.ToImmutable(), seq);
}
