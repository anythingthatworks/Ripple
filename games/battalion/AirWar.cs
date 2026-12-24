// The air war, every frame (from Players): what threatens the gunship at cs, and what it has left.
//  The missile site (a radar mast and launcher on the ground behind the gun, at site) sees it whenever the ground does not hide it and it is off the
//  ground clutter (25 m up): the pilot hears the radar ping. Tracked LockTime seconds (forgotten twice as fast while hidden) it fires a missile, which
//  leaves the launcher climbing steeply and turns at most MissileTurn rad/s toward it at MissileSpeed. With the ground between them (terrain masking)
//  the missile loses it and flies on blind; a flare (popped by the pilot) takes each missile within 1.5 km of
//  it with 2 chances in 3. A hit costs MissileDamage.
//  Gepards (Red's single tanks in the mission) see it within AaRange over open ground: AaSpinUp seconds to spin up (the pilot is warned), then a burst every
//  0.6 s, each hitting more the nearer and slower it is.
// now is the air war's own clock (AirClock), not battle time, which moves in half-second steps: the bursts are counted by it.
// Returns the new arsenal, missiles, spin-ups, bursts and flares; damage is taken off Hp here.
(Arsenal A, ImmutableArray<Missile> M, ImmutableSortedDictionary<int, float> Spin, ImmutableArray<Flak> Flak, ImmutableArray<Vector3> Flares)
    AirWar(HexMap m, Config c, float now, float dt, CraftState cs, Arsenal a, ImmutableArray<Missile> missiles, ImmutableArray<Vector3> flares,
        ImmutableSortedDictionary<int, float> spin, ImmutableArray<(int Unit, Vector3 P)> gepards, ImmutableArray<Flak> flak, Vector3 site, long seed)
{
    float hm = c.HexMeters;
    Vector3 me = cs.Position + new Vector3(0, 2, 0);
    float agl = cs.Position.Y - GroundY(m, hm, cs.Position.X, cs.Position.Z);
    bool lost = a.Hp <= 0;
    float hp = a.Hp;
    int lockLevel = 0;
    // the missile site's radar: a clear line from its mast, and off the ground clutter
    bool high = !lost && agl > 25 && TerrainClear(m, hm, site, me);
    float lockT = high ? a.LockT + dt : MathF.Max(0, a.LockT - dt * 2);
    ImmutableArray<Missile>.Builder next = ImmutableArray.CreateBuilder<Missile>();
    if (lockT >= c.LockTime && !missiles.Any(x => !x.Fooled))
    {
        // off the launcher on the ground, climbing steeply; it turns toward the gunship as it goes
        Vector3 toward = me - site;
        Vector3 up = Vector3.Normalize(Vector3.Normalize(toward with { Y = 0 }) * 0.35f + Vector3.UnitY);
        next.Add(new Missile(seed, site + new Vector3(0, 2, 0), up * c.MissileSpeed));
        lockT = 0;
    }
    if (high) lockLevel = 1;
    // flares fall and burn out (6 s)
    ImmutableArray<Vector3> fl = flares.Select(f => f + new Vector3(0, -8 * dt, 0)).Where(f => f.Y > GroundY(m, hm, f.X, f.Z)).ToImmutableArray();
    foreach (Missile x0 in missiles)
    {
        Missile x = x0 with { Age = x0.Age + dt };
        if (x.Age > 25) continue;
        // a fresh flare near it takes it, 2 times in 3
        if (!x.Fooled && fl.Length > 0)
        {
            Vector3 f = fl.MinBy(q => Vector3.Distance(q, x.P));
            if (Vector3.Distance(f, x.P) < 1500 && Hash01(x.Id, (int)(now * 4)) < 0.67f * dt * 4) x = x with { Fooled = true, Decoy = f };
        }
        bool sees = !lost && !x.Fooled && TerrainClear(m, hm, x.P, me);
        Vector3 goal = x.Fooled ? x.Decoy : sees ? me + (cs.Velocity * MathF.Min(3, Vector3.Distance(me, x.P) / c.MissileSpeed)) : x.P + x.V;
        Vector3 want = Vector3.Normalize(goal - x.P);
        Vector3 dir = Vector3.Normalize(x.V);
        float ang = MathF.Acos(Math.Clamp(Vector3.Dot(dir, want), -1, 1));
        float turn = c.MissileTurn * dt;
        Vector3 nd = ang <= turn || ang < 1e-4f ? want : Vector3.Normalize(Vector3.Lerp(dir, want, turn / ang));
        Vector3 p = x.P + nd * c.MissileSpeed * dt;
        if (p.Y < GroundY(m, hm, p.X, p.Z)) continue; // into the ground
        if (!lost && !x.Fooled && Vector3.Distance(p, me) < 9) { hp -= c.MissileDamage; continue; }
        if (x.Fooled && Vector3.Distance(p, x.Decoy) < 12) continue;
        next.Add(x with { P = p, V = nd * c.MissileSpeed });
        if (!x.Fooled && sees) lockLevel = 2;
    }
    // Gepards
    ImmutableSortedDictionary<int, float>.Builder sp = ImmutableSortedDictionary.CreateBuilder<int, float>();
    ImmutableArray<Flak>.Builder bursts = flak.Where(f => now - f.T < 1.5f).ToImmutableArray().ToBuilder();
    foreach ((int unit, Vector3 gp) in gepards)
    {
        Vector3 eye = gp + new Vector3(0, 3, 0);
        float d = Vector3.Distance(eye, me);
        if (lost || d > c.AaRange || !TerrainClear(m, hm, eye, me)) continue;
        float since = spin.TryGetValue(unit, out float t0) ? t0 : now;
        sp[unit] = since;
        if (lockLevel == 0) lockLevel = 3; // the radar's ping and a missile come first
        if (now - since < c.AaSpinUp) continue;
        // a burst every 0.6 s
        if ((int)((now - since) / 0.6f) == (int)((now - since - dt) / 0.6f)) continue;
        float speed = cs.Velocity.Length();
        float p = Math.Clamp(1.1f - d / c.AaRange, 0.1f, 0.85f) / (1 + speed / 40);
        hp -= 6 * p * c.AaDamage;
        float miss = (1 - p) * d * 0.02f;
        Vector3 off = new Vector3(Hash01(seed, unit) - 0.5f, Hash01(seed, unit + 7) - 0.5f, Hash01(seed, unit + 13) - 0.5f) * miss;
        bursts.Add(new Flak(eye, me + off, now));
    }
    Arsenal na = a with { Hp = MathF.Max(0, hp), LockT = lockT, Lock = lost ? 0 : lockLevel };
    if (!lost && na.Hp <= 0) na = na with { LostAt = now };
    return (na, next.ToImmutable(), sp.ToImmutable(), bursts.ToImmutable(), fl);
}
