// A round goes off: from its body's muzzle where it is now. Rifles and tank guns aim at a body of the target they have a
// clear shot at (trying three), leading it while it moves, with a scatter that grows with distance and suppression; with
// no clear shot the round is not fired (null). Shells arc onto the target hex with a scatter of a fifth of a hex (a third,
// unseen). f: how far into the tick the bodies are.
Round? ArmRound(Round r, HexMap m, float hm, float tickDt, ObstacleGrid obs, ImmutableArray<Hitbox> boxes, float f)
{
    Hitbox gun = null;
    foreach (var h in boxes) if (h.Body == r.ShooterBody) { gun = h; break; }
    if (gun is null) return null;
    var muzzle = Vector3.Lerp(gun.From, gun.To, f);
    Vector3 from, aim;
    float time;
    if (r.Kind == "art")
    {
        from = muzzle + new Vector3(0, 3, 0);
        var c = HexCenter(m, hm, r.ToTile);
        var rad = MathF.Sqrt(Hash01(r.Seq, 1)) * hm * (r.Unseen ? 0.35f : 0.2f);
        var ang = Hash01(r.Seq, 2) * MathF.Tau;
        var x = c.X + MathF.Cos(ang) * rad;
        var z = c.Y + MathF.Sin(ang) * rad;
        aim = new Vector3(x, GroundY(m, hm, x, z), z);
        time = 4 + Vector3.Distance(from, aim) / 300;
    }
    else
    {
        var tank = r.Kind == "tank";
        from = muzzle + new Vector3(0, tank ? 2.0f : 1.4f, 0);
        var targets = boxes.Where(h => h.Unit == r.Target).ToList();
        if (targets.Count == 0) return null;
        var first = (int)(Hash01(r.Seq, 3) * targets.Count);
        Vector3? at = null;
        var vel = Vector3.Zero;
        for (var k = 0; k < Math.Min(3, targets.Count) && at is null; k++)
        {
            var tb = targets[(first + k) % targets.Count];
            var p = Vector3.Lerp(tb.From, tb.To, f) + new Vector3(0, tb.Kind is UnitType.Inf or UnitType.Player ? 1.0f : 1.3f, 0);
            if (!ClearShot(m, hm, obs, from, p)) continue;
            at = p;
            if (f < 1) vel = (tb.To - tb.From) / tickDt;
        }
        if (at is not { } target) return null;
        var dist = MathF.Max(1, Vector3.Distance(from, target));
        time = dist / (tank ? 1100f : 800f);
        target += vel * MathF.Min(time, (1 - f) * tickDt);
        var spread = (tank ? 0.0012f : 0.003f) * (1 + r.From.Supp) * dist;
        var fwd = Vector3.Normalize(target - from);
        var side = Vector3.Cross(fwd, Vector3.UnitY);
        side = side.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(side);
        var up = Vector3.Cross(side, fwd);
        aim = target + side * ((Hash01(r.Seq, 4) + Hash01(r.Seq, 5) - 1) * 1.7f * spread) + up * ((Hash01(r.Seq, 6) + Hash01(r.Seq, 7) - 1) * 1.7f * spread);
    }
    var v = (aim - from) / time + new Vector3(0, 4.9f * time, 0);
    return r with { P = from, V = v, Age = 0, Life = time + (r.Kind == "art" ? 3 : 1.5f) };
}
