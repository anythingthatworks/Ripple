// The fire phase's shots become rounds: every living body of the firing platoon fires one (its share of the volley). Rifles
// and tank guns aim at one body of the target, leading it while it moves, with a scatter that grows with distance and
// suppression; artillery shells arc onto the target hex with a scatter of a fifth of a hex (a third, unseen). f: how far
// into the tick the bodies are.
(ImmutableArray<Round> Rounds, ImmutableArray<RoundFx> Fx) LaunchRounds(World w, ImmutableArray<Hitbox> boxes, long seq, float f)
{
    var hm = w.C.HexMeters;
    var rounds = ImmutableArray.CreateBuilder<Round>();
    var fx = ImmutableArray.CreateBuilder<RoundFx>();
    var byUnit = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Hitbox>>();
    foreach (var h in boxes)
    {
        if (!byUnit.TryGetValue(h.Unit, out var l)) byUnit[h.Unit] = l = new System.Collections.Generic.List<Hitbox>();
        l.Add(h);
    }
    Vector3 OnGround(Vector2 p) => new(p.X, GroundY(w.M, hm, p.X, p.Y), p.Y);
    foreach (var s in w.Fx)
    {
        if (!HasUnit(w, s.From)) continue;
        var shooter = w.U[w.Ix[s.From]];
        var muzzles = new System.Collections.Generic.List<Vector3>();
        if (byUnit.TryGetValue(s.From, out var guns)) foreach (var h in guns) muzzles.Add(Vector3.Lerp(h.From, h.To, f));
        if (muzzles.Count == 0) muzzles.Add(OnGround(UnitPos(w.M, hm, shooter)));
        var share = 1f / muzzles.Count;
        foreach (var muzzle in muzzles)
        {
            var id = seq + 1;
            Vector3 from, aim;
            float time, life;
            string kind;
            if (s.Kind == "art")
            {
                from = muzzle + new Vector3(0, 3, 0);
                var c = HexCenter(w.M, hm, s.ToTile);
                var rad = MathF.Sqrt(Hash01(id, 1)) * hm * (s.Unseen ? 0.35f : 0.2f);
                var ang = Hash01(id, 2) * MathF.Tau;
                aim = OnGround(new Vector2(c.X + MathF.Cos(ang) * rad, c.Y + MathF.Sin(ang) * rad));
                time = 4 + Vector3.Distance(from, aim) / 300;
                life = time + 3;
                kind = "art";
            }
            else
            {
                var tank = shooter.Type == UnitType.Tank;
                from = muzzle + new Vector3(0, tank ? 2.0f : 1.4f, 0);
                Vector3 at;
                var vel = Vector3.Zero;
                if (byUnit.TryGetValue(s.To, out var targets) && targets.Count > 0)
                {
                    var tb = targets[Math.Min(targets.Count - 1, (int)(Hash01(id, 3) * targets.Count))];
                    at = Vector3.Lerp(tb.From, tb.To, f) + new Vector3(0, tb.Kind is UnitType.Inf or UnitType.Player ? 1.0f : 1.3f, 0);
                    if (f < 1) vel = (tb.To - tb.From) / w.C.TickDt;
                }
                else if (HasUnit(w, s.To)) at = OnGround(UnitPos(w.M, hm, w.U[w.Ix[s.To]])) + new Vector3(0, 1, 0);
                else continue;
                var dist = MathF.Max(1, Vector3.Distance(from, at));
                time = dist / (tank ? 1100f : 800f);
                at += vel * MathF.Min(time, (1 - f) * w.C.TickDt);
                var spread = (tank ? 0.0012f : 0.003f) * (1 + shooter.Supp) * dist;
                var fwd = Vector3.Normalize(at - from);
                var side = Vector3.Cross(fwd, Vector3.UnitY);
                side = side.LengthSquared() < 1e-6f ? Vector3.UnitX : Vector3.Normalize(side);
                var up = Vector3.Cross(side, fwd);
                aim = at + side * ((Hash01(id, 4) + Hash01(id, 5) - 1) * 1.7f * spread) + up * ((Hash01(id, 6) + Hash01(id, 7) - 1) * 1.7f * spread);
                life = time + 1.5f;
                kind = tank ? "tank" : "rifle";
            }
            var v = (aim - from) / time + new Vector3(0, 4.9f * time, 0);
            seq = id;
            rounds.Add(new Round(id, kind, s.Side, s.From, shooter, s.To, from, v, 0, life, share, s.Assault, s.Unseen, s.Hidden));
            fx.Add(new RoundFx(w.T, kind, s.Side, from.X, from.Y, from.Z, v.X, v.Y, v.Z));
        }
    }
    return (rounds.ToImmutable(), fx.ToImmutable());
}
