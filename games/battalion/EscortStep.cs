// The escort dropship, every frame: players (entity, where, heading, their laser mark's Seq and where it fell) and the enemy's bodies (body, unit,
// where). A player's new laser mark sets it on that spot for 20 s, and it then keeps by him. It flies 35 m up behind and to the right of the
// player it keeps by (at most 45 m/s); set on a spot, it stands off toward it and turns to it, and from within 900 m fires bursts of six heavy
// rounds at the enemy within 10 m of the spot (at the spot itself if none), about half of them hitting. Returns the new state, its rounds, and
// the hits (unit, body) for the fire phase, credited to that player.
(EscortState S, ImmutableArray<DrillShot> Fx, ImmutableArray<(int Unit, int Body)> Hits) EscortStep(EscortState es, ImmutableArray<DrillShot> fx, float now, float dt,
    HexMap m, float hm, ImmutableArray<(int Id, Vector3 P, float Yaw, int Seq, Vector3 To)> players, ImmutableArray<(int Body, int Unit, Vector3 P)> foes)
{
    ImmutableArray<DrillShot>.Builder shots = fx.Where(x => now - x.T < 1).ToImmutableArray().ToBuilder();
    ImmutableArray<(int Unit, int Body)>.Builder hits = ImmutableArray.CreateBuilder<(int Unit, int Body)>();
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
    if (want.Length() > 45) want = want / want.Length() * 45;
    Vector3 v = Vector3.Lerp(es.V, want, MathF.Min(1, dt * 1.5f));
    p += v * dt;
    p.Y = MathF.Max(p.Y, GroundY(m, hm, p.X, p.Z) + 15);
    float face = engaging ? MathF.Atan2(es.Aim.X - p.X, p.Z - es.Aim.Z) : new Vector2(v.X, v.Z).Length() > 3 ? MathF.Atan2(v.X, -v.Z) : es.Yaw;
    float yaw = es.Yaw + Math.Clamp(WrapPi(face - es.Yaw), -1.2f * dt, 1.2f * dt);
    es = es with { P = p, V = v, Yaw = yaw };
    if (engaging && now >= es.NextRound && Vector3.Distance(p, es.Aim) < 900)
    {
        (int Body, int Unit, Vector3 P)[] near = foes.Where(x => new Vector2(x.P.X - es.Aim.X, x.P.Z - es.Aim.Z).Length() < 10).OrderBy(x => x.Body).ToArray();
        int k = es.Fired;
        float r1 = Scatter01(k, 1), r2 = Scatter01(k, 2), r3 = Scatter01(k, 3);
        Vector3 from = p + new Vector3(0, -1.8f, 0);
        if (near.Length > 0)
        {
            (int body, int unit, Vector3 at) = near[k % near.Length];
            bool hit = r1 < 0.5f;
            Vector3 aim = at + new Vector3(0, 1, 0);
            Vector3 end = hit ? aim : aim + new Vector3(r2 * 4 - 2, -1.2f, r3 * 4 - 2);
            shots.Add(new DrillShot(now, from, end, hit));
            if (hit) hits.Add((unit, body));
        }
        else shots.Add(new DrillShot(now, from, es.Aim + new Vector3(r2 * 3 - 1.5f, 0, r3 * 3 - 1.5f), false));
        es = es with { Fired = k + 1, NextRound = now + ((k + 1) % 6 == 0 ? 0.9f : 0.09f) };
    }
    return (es, shots.ToImmutable(), hits.ToImmutable());
}
