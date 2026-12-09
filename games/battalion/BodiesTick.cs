// Phase 9: every body moves toward its place in its platoon's formation, on its own: soldiers walk and tanks drive there at
// their own pace (BodyStep), so a platoon that turns wheels instead of throwing its tanks across the field. A platoon
// fields ceil(strength × bodies) of them; the most damaged bodies (hit by rounds) fall first, and the fallen stay where they
// fell.
void BodiesTick(Rising BodiesNow)
{
    if (Map.N == 0 || Economy.Length < 2) return;
    Config c = Settings;
    float hm = c.HexMeters;
    float dt = c.TickDt;
    ObstacleGrid obs = Obstacles;
    ImmutableSortedDictionary<int, ImmutableArray<(Entity B, BodyInfo I)>>.Builder byPlatoon = ImmutableSortedDictionary.CreateBuilder<int, ImmutableArray<(Entity B, BodyInfo I)>>();
    foreach ((Entity b, BodyInfo info) in Body)
        byPlatoon[info.Platoon] = (byPlatoon.TryGetValue(info.Platoon, out ImmutableArray<(Entity B, BodyInfo I)> l) ? l : ImmutableArray<(Entity, BodyInfo)>.Empty).Add((b, info));
    foreach ((Entity e, UnitState u) in Units)
    {
        if (IsPlayerT(u.Type)) continue;
        ImmutableSortedDictionary<int, Contact> known = Contacts.Length > u.Side ? Contacts[u.Side] : ImmutableSortedDictionary<int, Contact>.Empty;
        Vector2 pos = UnitPos(Map, hm, u);
        float heading = Heading(Map, hm, u, known);
        float yaw = FormYaw.Has(e) ? TurnToward(FormYaw[e], heading, (u.Type == UnitType.Inf ? 3f : 0.8f) * dt) : heading;
        if (!FormYaw.Has(e) || FormYaw[e] != yaw) FormYaw[e] = yaw;
        NetUnit[e] = new NetUnitView(u.Type, u.Side, pos.X, pos.Y, u.Strength, u.Supply, u.P.Kind, u.P.Node, u.P.Why, u.TrigName);
        if (!byPlatoon.TryGetValue(u.Id, out ImmutableArray<(Entity B, BodyInfo I)> bodies)) continue;
        TypeCfg tc = c.Types[(int)u.Type];
        int n = bodies.Length;
        int alive = u.Strength <= 0 ? 0 : Math.Clamp((int)MathF.Ceiling(u.Strength / 100 * n - 0.001f), 1, n);
        ImmutableHashSet<int> dead = bodies.OrderBy(x => x.I.Hp).ThenByDescending(x => x.I.Slot).Take(n - alive).Select(x => x.B.Id).ToImmutableHashSet();
        int perRow = u.Type == UnitType.Inf ? 3 : 2;
        int pose = u.Moving ? 1 : u.Entrench >= 0.5f ? 2 : SimTime - u.LastFired < 3 ? 3 : 0;
        // bodies keep up with the platoon and catch up when behind (m/s)
        float vmax = tc.Speed * hm * 1.6f + (u.Type == UnitType.Inf ? 1.5f : 3f);
        float sin = MathF.Sin(yaw), cos = MathF.Cos(yaw);
        int k = 0;
        foreach ((Entity b, BodyInfo info) in bodies.OrderBy(x => x.I.Slot))
        {
            bool isDead = dead.Contains(b.Id);
            int idx = isDead ? info.Slot : k++;
            int row = idx / perRow;
            float col = idx % perRow - (perRow - 1) / 2f;
            float sp = tc.BodySpacing;
            float right = (col + Jitter(b.Id, 1) * 0.5f) * sp;
            float back = (row + Jitter(b.Id, 2) * 0.5f) * sp;
            // right = (cos, sin), back = (-sin, cos) for yaw measured clockwise from north (-z)
            Vector2 slot = new Vector2(pos.X + right * cos - back * sin, pos.Y + right * sin + back * cos);
            slot = ClearOf(obs, slot, u.Type == UnitType.Inf ? 0.8f : 2.5f);
            BodyAt was = Placed.Has(b) ? Placed[b] : null;
            Vector2 p;
            float face;
            if (was is null || Vector2.Distance(new Vector2(was.To.X, was.To.Z), slot) > 6 * hm) (p, face) = (slot, yaw);
            else if (isDead) (p, face) = (new Vector2(was.To.X, was.To.Z), was.Yaw);
            else (p, face) = BodyStep(u.Type, new Vector2(was.To.X, was.To.Z), was.Yaw, slot, yaw, vmax, dt);
            Vector3 to = new Vector3(p.X, GroundY(Map, hm, p.X, p.Y), p.Y);
            Placed[b] = new BodyAt(was?.To ?? to, to, was?.Yaw ?? face, face, !isDead, u.Id, u.Type, u.Side, pose);
        }
    }
}
