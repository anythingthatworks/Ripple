// The escort gunship, every frame: players (entity, where, heading, their laser mark's Seq and where it fell) and the enemy's bodies (body, unit,
// where). A player's new laser mark sets it on that spot for 20 s, and it then keeps by him. It flies 35 m up behind and to the right of the
// player it keeps by (at most 70 m/s); set on a spot, it stands off toward it and turns to it, and from within 1200 m fires what the Heron
// fires: the chin gun (a round every 0.06 s in bursts of 20, 300 m/s, scattering 0.03 rad; it hurts every soldier within 4 m of where it
// strikes) and rockets (one every 0.4 s in salvos of four, five seconds apart, 160 m/s; every soldier within 10 m), at the enemy near the
// spot (at the spot itself if none). Rounds are settled when they get there. Returns the new state, its rounds, and the hits (unit, body,
// damage) for the fire phase, credited to that player.
(EscortState S, ImmutableArray<EscortShot> Fx, ImmutableArray<(int Unit, int Body, float Damage)> Hits) EscortStep(EscortState es, ImmutableArray<EscortShot> fx, float now, float dt,
    HexMap m, float hm, ImmutableArray<(int Id, Vector3 P, float Yaw, int Seq, Vector3 To)> players, ImmutableArray<(int Body, int Unit, Vector3 P)> foes,
    float chinDamage, float rocketDamage)
{
    ImmutableArray<(int Unit, int Body, float Damage)>.Builder hits = ImmutableArray.CreateBuilder<(int Unit, int Body, float Damage)>();
    // its own clock: the battle's time moves in half-second steps, the escort's runs on smoothly within each
    float clock = Math.Clamp(es.Clock + dt, now, now + 0.5f);
    es = es with { Clock = clock };
    now = clock;
    // the rounds that got there: every soldier near where each struck
    ImmutableArray<EscortShot>.Builder shots = ImmutableArray.CreateBuilder<EscortShot>();
    foreach (EscortShot s in fx)
    {
        if (s.Done && now - s.Arrive > 0.5f) continue;
        if (!s.Done && now >= s.Arrive)
        {
            float reach = s.Rocket ? 10 : 4;
            foreach ((int body, int unit, Vector3 at) in foes)
                if (Vector3.Distance(at + new Vector3(0, 1, 0), s.To) < reach) hits.Add((unit, body, s.Rocket ? rocketDamage : chinDamage));
            shots.Add(s with { Done = true });
        }
        else shots.Add(s);
    }
    if (players.Length == 0) return (es, shots.ToImmutable(), hits.ToImmutable());
    ImmutableSortedDictionary<int, int>.Builder seen = es.Seen.ToBuilder();
    foreach ((int id, Vector3 _, float _, int sq, Vector3 to) in players)
    {
        if (sq <= 0) continue;
        bool had = seen.TryGetValue(id, out int was);
        if (had && was != sq) es = es with { Aim = to, AimUntil = now + 20, Follow = id };
        seen[id] = sq;
    }
    es = es with { Seen = seen.ToImmutable() };
    (int Id, Vector3 P, float Yaw, int Seq, Vector3 To) f = players.Any(p => p.Id == es.Follow) ? players.First(p => p.Id == es.Follow) : players[0];
    if (es.Follow != f.Id) es = es with { Follow = f.Id };
    bool engaging = now < es.AimUntil;
    Vector3 fwd = new Vector3(MathF.Sin(f.Yaw), 0, -MathF.Cos(f.Yaw)), right = new Vector3(MathF.Cos(f.Yaw), 0, MathF.Sin(f.Yaw));
    Vector3 goal = f.P - fwd * 25 + right * 20;
    if (engaging)
    {
        Vector3 to = es.Aim - f.P;
        to.Y = 0;
        float d = to.Length();
        goal = f.P + (d > 1 ? to / d * MathF.Min(80, d * 0.3f) : Vector3.Zero) + right * 18;
    }
    goal.Y = GroundY(m, hm, goal.X, goal.Z) + 35;
    Vector3 p = es.P == Vector3.Zero ? goal : es.P;
    Vector3 want = (goal - p) * 0.6f;
    if (want.Length() > 70) want = want / want.Length() * 70;
    Vector3 v = Vector3.Lerp(es.V, want, MathF.Min(1, dt * 1.5f));
    p += v * dt;
    p.Y = MathF.Max(p.Y, GroundY(m, hm, p.X, p.Z) + 15);
    float face = engaging ? MathF.Atan2(es.Aim.X - p.X, p.Z - es.Aim.Z) : new Vector2(v.X, v.Z).Length() > 3 ? MathF.Atan2(v.X, -v.Z) : es.Yaw;
    float yaw = es.Yaw + Math.Clamp(WrapPi(face - es.Yaw), -1.2f * dt, 1.2f * dt);
    es = es with { P = p, V = v, Yaw = yaw };
    if (!engaging || Vector3.Distance(p, es.Aim) > 1200) return (es, shots.ToImmutable(), hits.ToImmutable());
    Vector3 hf = new Vector3(MathF.Sin(yaw), 0, -MathF.Cos(yaw)), hr = new Vector3(MathF.Cos(yaw), 0, MathF.Sin(yaw));
    (int Body, int Unit, Vector3 P)[] near = foes.Where(x => new Vector2(x.P.X - es.Aim.X, x.P.Z - es.Aim.Z).Length() < 12).OrderBy(x => x.Body).ToArray();
    // where a round from `from` goes: at one of the enemy near the spot (or the spot), scattered by `spread` radians at that range
    Vector3 Strike(Vector3 from, int k, float spread)
    {
        Vector3 at = near.Length > 0 ? near[k % near.Length].P + new Vector3(0, 1, 0) : es.Aim + new Vector3(0, 0.5f, 0);
        float range = Vector3.Distance(from, at);
        float a = Scatter01(k, 1) * MathF.Tau, r = MathF.Sqrt(Scatter01(k, 2)) * spread * range;
        Vector3 off = new Vector3(MathF.Cos(a) * r, 0, MathF.Sin(a) * r);
        Vector3 end = at + off;
        end.Y = MathF.Max(GroundY(m, hm, end.X, end.Z) + 0.3f, at.Y - 1);
        return end;
    }
    for (int burst = 0; burst < 3 && now >= es.NextRound; burst++)
    {
        // the chin gun under the nose
        int k = es.Fired;
        Vector3 from = p + hf * 9.7f + new Vector3(0, 0.1f, 0);
        Vector3 end = Strike(from, k, 0.03f);
        float tf = MathF.Max(es.NextRound, now - dt); // when it was due: rounds fired in one frame keep their spacing
        shots.Add(new EscortShot(tf, from, end, false, tf + Vector3.Distance(from, end) / 300));
        es = es with { Fired = k + 1, NextRound = now + ((k + 1) % 20 == 0 ? 0.8f : 0.06f) };
    }
    if (now >= es.NextRocket)
    {
        // the rocket pods under the wing roots, left and right in turn
        int k = es.Rockets;
        Vector3 from = p + hr * ((k % 2) * 7f - 3.5f) + hf * 1.5f + new Vector3(0, 3.2f, 0);
        Vector3 end = Strike(from, k * 7 + 3, 0.012f);
        shots.Add(new EscortShot(now, from, end, true, now + Vector3.Distance(from, end) / 160));
        es = es with { Rockets = k + 1, NextRocket = now + ((k + 1) % 4 == 0 ? 5f : 0.4f) };
    }
    return (es, shots.ToImmutable(), hits.ToImmutable());
}
