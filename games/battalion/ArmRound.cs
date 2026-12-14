// A round goes off: from its body's muzzle (Muzzle) where it is now; a tank or SPG only once its turret points there. Rifles and tank guns aim at a body of the target they have a
// clear shot at (trying three), leading it while it moves, with a scatter that grows with distance and suppression; with
// no clear shot the round does not go off now (null; FlyRounds tries again for a while). Shells arc onto the target hex with a scatter of a fifth of a hex (a third,
// unseen). f: how far into the tick the bodies are.
Round? ArmRound(Round r, HexMap m, float hm, float tickDt, ObstacleGrid obs, ImmutableArray<Hitbox> boxes, float f)
{
    Hitbox gun = null;
    foreach (Hitbox h in boxes) if (h.Body == r.ShooterBody) { gun = h; break; }
    if (gun is null) return null;
    Vector3 muzzle = Vector3.Lerp(gun.From, gun.To, f);
    Vector3 from = Muzzle(gun, muzzle), aim;
    float time;
    if (r.Kind == "art")
    {
        Vector2 c = HexCenter(m, hm, r.ToTile);
        float rad = MathF.Sqrt(Hash01(r.Seq, 1)) * hm * (r.Unseen ? 0.35f : 0.2f);
        float ang = Hash01(r.Seq, 2) * MathF.Tau;
        float x = c.X + MathF.Cos(ang) * rad;
        float z = c.Y + MathF.Sin(ang) * rad;
        aim = new Vector3(x, GroundY(m, hm, x, z), z);
        if (MathF.Abs(WrapPi(GunLay(UnitType.Art, muzzle, aim).Turret - gun.Turret)) > 0.12f) return null; // the turret is still coming round
        time = 4 + Vector3.Distance(from, aim) / 300;
    }
    else
    {
        bool tank = r.Kind == "tank";
        bool rocket = r.Kind == "rocket";
        System.Collections.Generic.List<Hitbox> targets = boxes.Where(h => h.Unit == r.Target).ToList();
        if (targets.Count == 0) return null;
        int first = (int)(Hash01(r.Seq, 3) * targets.Count);
        Vector3? at = null;
        Vector3 vel = Vector3.Zero;
        for (int k = 0; k < Math.Min(3, targets.Count) && at is null; k++)
        {
            Hitbox tb = targets[(first + k) % targets.Count];
            Vector3 p = Vector3.Lerp(tb.From, tb.To, f) + new Vector3(0, tb.Kind is UnitType.Inf or UnitType.Player ? EyeUp(tb.Stance) * 0.7f : 1.3f, 0);
            if (tank && MathF.Abs(WrapPi(MathF.Atan2(p.X - muzzle.X, muzzle.Z - p.Z) - gun.Turret)) > 0.1f) continue; // the turret is still coming round
            if (!ClearShot(m, hm, obs, from, p)) continue;
            at = p;
            if (f < 1) vel = (tb.To - tb.From) / tickDt;
        }
        if (at is not { } target) return null;
        float dist = MathF.Max(1, Vector3.Distance(from, target));
        time = dist / (tank ? 1100f : rocket ? 240f : 800f);
        target += vel * MathF.Min(time, (1 - f) * tickDt);
        float spread = (tank ? 0.0012f : rocket ? 0.002f : 0.003f) * (1 + r.From.Supp) * dist;
        Vector3 fwd = Vector3.Normalize(target - from);
        Vector3 side = Vector3.Cross(fwd, Vector3.UnitY);
        side = side.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(side);
        Vector3 up = Vector3.Cross(side, fwd);
        aim = target + side * ((Hash01(r.Seq, 4) + Hash01(r.Seq, 5) - 1) * 1.7f * spread) + up * ((Hash01(r.Seq, 6) + Hash01(r.Seq, 7) - 1) * 1.7f * spread);
    }
    Vector3 v = (aim - from) / time + new Vector3(0, 4.9f * time, 0);
    return r with { P = from, V = v, Age = 0, Life = time + (r.Kind == "art" ? 3 : 1.5f) };
}
