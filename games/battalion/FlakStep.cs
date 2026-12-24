// Red's flak guns and their shells, every frame (from Players; clock: AirClock). A gun with the gunship within FlakRange and no hill in between lays on it
// (FlakLay seconds), then fires every FlakEvery seconds, where it will be when the shell gets there. A shell always gets there: it is kept on the gunship
// however it turns, and its burst costs FlakDamage. Staying out of range, behind a hill, or knocking the guns out is the only way past.
(ImmutableArray<FlakShell> Shells, ImmutableArray<(int Id, FlakGun G)> Guns, float Hp, bool Firing) FlakStep(HexMap m, Config c, float clock, float dt,
    CraftState cs, float hp, ImmutableArray<(int Id, FlakGun G)> guns, ImmutableArray<FlakShell> shells)
{
    Vector3 me = cs.Position + new Vector3(0, 2, 0);
    bool lost = hp <= 0, firing = false;
    ImmutableArray<FlakShell>.Builder fly = ImmutableArray.CreateBuilder<FlakShell>();
    foreach (FlakShell s0 in shells)
    {
        float f = s0.F + dt / s0.Flight;
        if (f >= 1)
        {
            if (!lost) hp -= c.FlakDamage;
            continue;
        }
        fly.Add(s0 with { F = f, To = lost ? s0.To : me + cs.Velocity * ((1 - f) * s0.Flight) });
    }
    ImmutableArray<(int Id, FlakGun G)>.Builder next = ImmutableArray.CreateBuilder<(int Id, FlakGun G)>();
    foreach ((int id, FlakGun g0) in guns)
    {
        FlakGun g = g0;
        Vector3 eye = g.P + new Vector3(0, 2.2f, 0);
        if (lost || g.Hp <= 0 || Vector3.Distance(eye, me) > c.FlakRange || !TerrainClear(m, c.HexMeters, eye, me)) g = g.SeenAt < 0 ? g : g with { SeenAt = -1 };
        else
        {
            firing = true;
            if (g.SeenAt < 0) g = g with { SeenAt = clock };
            if (clock - g.SeenAt >= c.FlakLay && clock >= g.Next)
            {
                // how long the shell flies to where the gunship will be by then
                float t = Vector3.Distance(eye, me) / c.FlakSpeed;
                for (int k = 0; k < 4; k++) t = Vector3.Distance(eye, me + cs.Velocity * t) / c.FlakSpeed;
                t = MathF.Max(0.1f, t);
                fly.Add(new FlakShell(id * 100000L + g.Shots, eye, me + cs.Velocity * t, 0, t));
                g = g with { Shots = g.Shots + 1, Next = clock + c.FlakEvery * (0.9f + 0.2f * Hash01(id, g.Shots)) };
            }
        }
        next.Add((id, g));
    }
    return (fly.ToImmutable(), next.ToImmutable(), hp, firing);
}
