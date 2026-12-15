// A round goes off: from its body's muzzle (Muzzle) where it is now; a tank or SPG only once its turret points there. Rifles and tank guns aim at a body of the target they have a
// clear shot at (trying three; a rifleman who sees none of them takes the nearest enemy he does see), leading it while it moves (a man down in a trench: over its edge), with a scatter that grows with distance and suppression, most of it the burst's and the rest each round's; the launcher
// goes off only once it is on his shoulder, and he fires his rifle only once it is not; with
// no clear shot the round does not go off now (null; FlyRounds tries again for a while). Shells arc onto the target hex with a scatter of half a hex (a whole one,
// unseen). f: how far into the tick the bodies are.
Round? ArmRound(Round r, HexMap m, float hm, float tickDt, ObstacleGrid obs, HitIndex boxes, float f)
{
    if (!boxes.ByBody.TryGetValue(r.ShooterBody, out Hitbox gun)) return null;
    Vector3 muzzle = Vector3.Lerp(gun.From, gun.To, f);
    Vector3 from = Muzzle(gun, muzzle), aim;
    float time;
    if (r.Kind == "art")
    {
        Vector2 c = HexCenter(m, hm, r.ToTile);
        float rad = MathF.Sqrt(Hash01(r.Seq, 1)) * hm * (r.Unseen ? 1f : 0.5f);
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
        bool turret = gun.Kind == UnitType.Tank;
        if (gun.Kind == UnitType.Inf && rocket != (gun.Arms == Arms.Tube)) return null;
        System.Collections.Generic.List<Hitbox> targets = boxes.ByUnit.TryGetValue(r.Target, out System.Collections.Generic.List<Hitbox> own) ? own : new System.Collections.Generic.List<Hitbox>();
        int first = (int)(Hash01(r.Seq, 3) * targets.Count);
        Vector3? at = null;
        Vector3 vel = Vector3.Zero;
        bool Try(Hitbox tb)
        {
            Vector3 p = AimPoint(tb, Vector3.Lerp(tb.From, tb.To, f));
            if (tb.Kind == UnitType.Inf) p.Y = MathF.Max(p.Y, GroundY(m, hm, p.X, p.Z) + 0.35f);
            if (turret && MathF.Abs(WrapPi(MathF.Atan2(p.X - muzzle.X, muzzle.Z - p.Z) - gun.Turret)) > 0.1f) return false; // the turret is still coming round
            if (!ClearShot(m, hm, obs, from, p)) return false;
            at = p;
            if (f < 1) vel = (tb.To - tb.From) / tickDt;
            return true;
        }
        for (int k = 0; k < Math.Min(rocket ? 9 : 3, targets.Count) && at is null; k++) Try(targets[(first + k) % targets.Count]);
        // none of them in sight of this man: whoever he does see, the nearest enemy of three other squads
        if (at is null && r.Kind == "rifle" && !turret)
            foreach (Hitbox tb in boxes.ByUnit.Values.Where(u => u[0].Side != r.Side && u[0].Unit != r.Target && u[0].Kind != UnitType.Log && Vector3.DistanceSquared(u[0].To, muzzle) < r.Reach * r.Reach)
                .Select(u => u.MinBy(h => Vector3.DistanceSquared(h.To, muzzle))).OrderBy(h => Vector3.DistanceSquared(h.To, muzzle)).Take(3))
                if (Try(tb)) break;
        if (at is not { } target) return null;
        float dist = MathF.Max(1, Vector3.Distance(from, target));
        time = dist / (rocket ? 250f : BoltSpeed(r.Kind));
        target += vel * MathF.Min(time, (1 - f) * tickDt);
        float unsteady = turret ? 1 : 1 + 2 * r.From.Unit.Supp + (r.From.Unit.Moving ? 0.6f : 0);
        // men under fire shoot far worse than on a range: some 12 mils for a rifle, 9 for a machine gun on its bipod, so most rounds miss
        float spread = (tank ? 0.0012f : rocket ? 0.004f : turret ? 0.005f : gun.Arms == Arms.MachineGun ? 0.014f : 0.018f) * unsteady * dist;
        Vector3 fwd = Vector3.Normalize(target - from);
        Vector3 side = Vector3.Cross(fwd, Vector3.UnitY);
        side = side.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(side);
        Vector3 up = Vector3.Cross(side, fwd);
        float Off(int k) => (Hash01(r.Burst, k) + Hash01(r.Burst, k + 1) - 1) * 1.5f + (Hash01(r.Seq, k) + Hash01(r.Seq, k + 1) - 1) * 0.8f;
        aim = target + side * (Off(4) * spread) + up * (Off(6) * spread);
    }
    Vector3 v = (aim - from) / time + (IsBolt(r.Kind) ? Vector3.Zero : new Vector3(0, 4.9f * time, 0)); // bolts fly straight
    return r with { P = from, V = v, Age = 0, Life = time + (r.Kind == "art" ? 3 : 1.5f) };
}
