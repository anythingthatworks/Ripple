// Phase 9: every body moves toward its place, on its own: soldiers walk and tanks drive there at their own pace (BodyStep), so a
// platoon that turns wheels instead of throwing its tanks across the field. A platoon fields ceil(strength × bodies) of them;
// the most damaged bodies (hit by rounds) fall first (the rocket man last of equals), and the fallen stay where they fell.
//  A squad in a fight (it fired or was hit lately, or sees an enemy within 18 hexes) that stands still spreads into a line facing the enemy,
//  and each soldier finds himself cover near his place in it (FindCover): he keeps down behind it, steps out while he has a
//  round to fire, and steps back. On the move in a fight soldiers run crouched.
//  Tanks and SPGs lay their turret and barrel on what they last fired at (GunLay) as fast as a turret turns, whatever the
//  hull does, and bring them back to the front when they have not fired for a while.
void BodiesTick(Rising BodiesNow)
{
    if (Map.N == 0 || Sides.Length < 2) return;
    Config c = Settings;
    float hm = c.HexMeters;
    float dt = c.TickDt;
    ObstacleGrid obs = Obstacles;
    ImmutableSortedDictionary<int, ImmutableArray<(Entity B, BodyInfo I)>>.Builder byPlatoon = ImmutableSortedDictionary.CreateBuilder<int, ImmutableArray<(Entity B, BodyInfo I)>>();
    foreach ((Entity b, BodyInfo info) in Body)
        byPlatoon[info.Platoon] = (byPlatoon.TryGetValue(info.Platoon, out ImmutableArray<(Entity B, BodyInfo I)> l) ? l : ImmutableArray<(Entity, BodyInfo)>.Empty).Add((b, info));
    System.Collections.Generic.Dictionary<int, UnitState> units = new System.Collections.Generic.Dictionary<int, UnitState>();
    foreach ((Entity _, UnitState v) in Units) units[v.Id] = v;
    System.Collections.Generic.HashSet<int> loaded = new System.Collections.Generic.HashSet<int>(); // bodies with a round waiting to go off
    foreach (Round r in Rounds) if (r.Age < 0) loaded.Add(r.ShooterBody);
    foreach (Round r in Launched) if (r.Seq > RoundsTaken) loaded.Add(r.ShooterBody);
    foreach ((Entity e, UnitState u) in Units)
    {
        if (IsPlayerT(u.Type)) continue;
        ImmutableSortedDictionary<int, Contact> known = Contacts.Length > u.Side ? Contacts[u.Side] : ImmutableSortedDictionary<int, Contact>.Empty;
        Vector2 pos = UnitPos(Map, hm, u);
        float heading = Heading(Map, hm, u, known);
        // who it is fighting: what it last fired at, else the nearest enemy it knows of, else whoever hit it
        bool foot = u.Type == UnitType.Inf;
        Vector2? foe = null;
        if (SimTime - u.LastFired < 25 && u.AimUnit >= 0 && units.TryGetValue(u.AimUnit, out UnitState aimed)) foe = UnitPos(Map, hm, aimed);
        else if (foot)
        {
            Contact near = known.Values.Where(k => k.Seen && k.Type != UnitType.Log && Hdist(Map, k.Tile, u.Tile) <= 18).MinBy(k => Hdist(Map, k.Tile, u.Tile) * 10000 + k.Id);
            if (near is not null) foe = HexCenter(Map, hm, near.Tile);
            else if (SimTime - u.LastHitT < 15 && known.TryGetValue(u.LastHitBy, out Contact by)) foe = HexCenter(Map, hm, by.Tile);
        }
        bool fight = foot && foe is not null && Vector2.DistanceSquared(foe.Value, pos) > 1;
        bool line = fight && !u.Moving;
        if (line)
        {
            float toFoe = MathF.Atan2(foe.Value.X - pos.X, pos.Y - foe.Value.Y);
            // the line only wheels for an enemy well off its front, so men do not run about as targets change
            heading = FormYaw.Has(e) && MathF.Abs(WrapPi(toFoe - FormYaw[e])) < 0.6f ? FormYaw[e] : toFoe;
        }
        float yaw = FormYaw.Has(e) ? TurnToward(FormYaw[e], heading, (foot ? 3f : 0.8f) * dt) : heading;
        if (!FormYaw.Has(e) || FormYaw[e] != yaw) FormYaw[e] = yaw;
        TypeCfg tc = c.Types[(int)u.Type];
        bool truck = u.Type == UnitType.Log;
        NetUnit[e] = new NetUnitView(u.Type, u.Side, pos.X, pos.Y, u.Strength, u.Supply, u.P.Kind, u.P.Node, u.P.Why, u.TrigName, u.Call, u.Assaulter,
            tc.AmmoCost > 0 ? (int)(u.Supply / tc.AmmoCost * tc.Burst) : 0, tc.AmmoCost > 0 ? (int)(tc.MaxSupply / tc.AmmoCost * tc.Burst) : 0, truck ? u.Cargo : 0, truck ? c.LogCapacity : 0);
        if (!byPlatoon.TryGetValue(u.Id, out ImmutableArray<(Entity B, BodyInfo I)> bodies)) continue;
        int n = bodies.Length;
        int alive = u.Strength <= 0 ? 0 : Math.Clamp((int)MathF.Ceiling(u.Strength / 100 * n - 0.001f), 1, n);
        ImmutableHashSet<int> dead = bodies.OrderBy(x => x.I.Hp).ThenBy(x => foot && x.I.Slot == n - 1 ? 1 : 0).ThenByDescending(x => x.I.Slot).Take(n - alive).Select(x => x.B.Id).ToImmutableHashSet();
        int rocket = foot ? bodies.Where(x => !dead.Contains(x.B.Id)).Select(x => x.B.Id).DefaultIfEmpty(-1).Max() : -1;
        int perRow = !foot ? 2 : line ? 5 : 3;
        // bodies keep up with the platoon and catch up when behind (m/s)
        float vmax = tc.Speed * hm * 1.6f + (foot ? 1.5f : 3f);
        float sin = MathF.Sin(yaw), cos = MathF.Cos(yaw);
        Vector3 foeAt = foe is { } at ? new Vector3(at.X, GroundY(Map, hm, at.X, at.Y) + 1, at.Y) : Vector3.Zero;
        bool laid = !foot && SimTime - u.LastFired < 40 && (u.Type == UnitType.Art ? u.AimTile >= 0 : foe is not null);
        Vector3 layAt = foeAt;
        if (laid && u.Type == UnitType.Art) { Vector2 h = HexCenter(Map, hm, u.AimTile); layAt = new Vector3(h.X, GroundY(Map, hm, h.X, h.Y), h.Y); }
        System.Collections.Generic.List<Vector2> covers = new System.Collections.Generic.List<Vector2>();
        int k = 0;
        foreach ((Entity b, BodyInfo info) in bodies.OrderBy(x => x.I.Slot))
        {
            bool isDead = dead.Contains(b.Id);
            int idx = isDead || line ? info.Slot : k++; // in a fight nobody shifts to fill a gap
            int row = idx / perRow;
            float col = idx % perRow - (perRow - 1) / 2f;
            float sp = tc.BodySpacing;
            float right = (col + Jitter(b.Id, 1) * 0.5f) * sp;
            float back = (row + Jitter(b.Id, 2) * 0.5f) * sp;
            // right = (cos, sin), back = (-sin, cos) for yaw measured clockwise from north (-z)
            Vector2 slot = new Vector2(pos.X + right * cos - back * sin, pos.Y + right * sin + back * cos);
            slot = ClearOf(obs, slot, foot ? 0.8f : 2.5f);
            BodyAt was = Placed.Has(b) ? Placed[b] : null;
            Vector2 p;
            float face;
            int stance = 0;
            if (was is null || (!isDead && Vector2.Distance(new Vector2(was.To.X, was.To.Z), slot) > 6 * hm)) (p, face) = (slot, yaw);
            else if (isDead) (p, face, stance) = (new Vector2(was.To.X, was.To.Z), was.Yaw, was.Stance);
            else
            {
                Vector2 here = new Vector2(was.To.X, was.To.Z);
                if (line)
                {
                    CoverSpot spot = Covering.Has(b) ? Covering[b] : null;
                    Vector2 f2 = foe.Value;
                    if (spot is null || Vector2.Distance(spot.Slot, slot) > 6 || Vector2.Distance(spot.Foe, f2) > 0.15f * Vector2.Distance(f2, slot) + 5)
                        Covering[b] = spot = FindCover(Map, hm, obs, slot, foeAt, b.Id, b.Id == rocket, covers);
                    covers.Add(spot.Hide);
                    bool fire = loaded.Contains(b.Id);
                    Vector2 go = fire ? spot.Peek : spot.Hide;
                    bool there = Vector2.Distance(here, go) < 2.5f;
                    stance = !there ? 1 : fire ? spot.PeekStance : spot.Stance;
                    (p, face) = BodyStep(u.Type, here, here, was.Yaw, go, yaw, vmax, dt);
                    if (there) face = TurnToward(was.Yaw, MathF.Atan2(f2.X - p.X, p.Y - f2.Y), 6 * dt);
                }
                else
                {
                    if (Covering.Has(b)) Covering.Remove(b);
                    if (fight) stance = 1;
                    (p, face) = BodyStep(u.Type, new Vector2(was.From.X, was.From.Z), here, was.Yaw, slot, yaw, vmax, dt);
                }
            }
            Vector3 to = new Vector3(p.X, GroundY(Map, hm, p.X, p.Y), p.Y);
            float turret = face, gun = 0;
            if (u.Type is UnitType.Tank or UnitType.Art)
            {
                bool tank = u.Type == UnitType.Tank;
                (float wantT, float wantG) = laid ? GunLay(u.Type, to, layAt) : (face, tank ? 0 : 0.12f);
                turret = was is null ? face : isDead ? was.Turret : TurnToward(was.Turret, wantT, (tank ? 0.7f : 0.4f) * dt);
                gun = was is null ? 0 : isDead ? was.Gun : was.Gun + Math.Clamp(wantG - was.Gun, -0.25f * dt, 0.25f * dt);
            }
            Placed[b] = new BodyAt(was?.To ?? to, to, was?.Yaw ?? face, face, !isDead, u.Id, u.Type, u.Side, stance, b.Id == rocket, turret, gun);
        }
    }
}
