// Phase 9: every body moves toward its place, on its own: soldiers walk and tanks drive there at their own pace (BodyStep), so a
// platoon that turns wheels instead of throwing its tanks across the field. The dead are not among them any more (Fallen);
// the last of a squad's men left carries the rocket launcher, so it changes hands only when he falls.
//  Men riding their platoon's trucks (RidePhase) run to them, climb on and sit on the benches; off them, they spread out from where the trucks stand.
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
    // where the vehicles are, so that they keep apart, and the trucks of each truck unit, moved before their riders
    System.Collections.Generic.List<(int Id, Vector2 P)> cars = new System.Collections.Generic.List<(int Id, Vector2 P)>();
    foreach ((Entity b, BodyAt at) in Placed) if (at.Kind != UnitType.Inf) cars.Add((b.Id, new Vector2(at.To.X, at.To.Z)));
    System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<(int Body, BodyAt At)>> trucks = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<(int Body, BodyAt At)>>();
    foreach (UnitState u in units.Values.OrderBy(v => v.Type == UnitType.Log ? 0 : 1).ThenBy(v => v.Id))
    {
        if (IsPlayerT(u.Type)) continue;
        Entity e = new Entity(u.Id);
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
            tc.MaxSupply > 0 ? (int)(u.Supply / tc.MaxSupply * tc.Rounds) : 0, tc.Rounds, truck ? u.Cargo : 0, truck ? c.LogCapacity * u.Fit / 100 : 0, u.Ride);
        if (!byPlatoon.TryGetValue(u.Id, out ImmutableArray<(Entity B, BodyInfo I)> bodies)) continue;
        int n = bodies.Length;
        int rocket = foot ? bodies.Max(x => x.B.Id) : -1;
        System.Collections.Generic.List<(int Body, BodyAt At)> ride = u.Ride >= 0 && trucks.TryGetValue(u.Ride, out System.Collections.Generic.List<(int Body, BodyAt At)> under) ? under : null;
        int perRow = !foot ? 2 : line ? 5 : 3;
        // bodies keep up with the platoon and catch up when behind (m/s): a man with his kit runs 5 at best
        float vmax = foot ? 5 : tc.Speed * hm * c.Pace / tc.Road * 1.15f + 1;
        float sin = MathF.Sin(yaw), cos = MathF.Cos(yaw);
        Vector3 foeAt = foe is { } at ? new Vector3(at.X, GroundY(Map, hm, at.X, at.Y) + 1, at.Y) : Vector3.Zero;
        bool laid = !foot && SimTime - u.LastFired < (u.Type == UnitType.Art ? 60 : 40) && (u.Type == UnitType.Art ? u.AimTile >= 0 : foe is not null);
        Vector3 layAt = foeAt;
        if (laid && u.Type == UnitType.Art) { Vector2 h = HexCenter(Map, hm, u.AimTile); layAt = new Vector3(h.X, GroundY(Map, hm, h.X, h.Y), h.Y); }
        System.Collections.Generic.List<Vector2> covers = new System.Collections.Generic.List<Vector2>();
        int k = 0;
        foreach ((Entity b, BodyInfo info) in bodies.OrderBy(x => x.I.Slot))
        {
            int idx = line ? info.Slot : k++; // in a fight nobody shifts to fill a gap
            int row = idx / perRow;
            float col = idx % perRow - (perRow - 1) / 2f;
            float sp = tc.BodySpacing;
            float loose = foot ? 1.1f : 0.3f; // nobody lies down in ruled rows
            float right = (col + (line && (row & 1) == 1 ? 0.5f : 0) + Jitter(b.Id, 1) * loose) * sp;
            float back = (row + Jitter(b.Id, 2) * loose) * sp;
            // right = (cos, sin), back = (-sin, cos) for yaw measured clockwise from north (-z)
            Vector2 slot = new Vector2(pos.X + right * cos - back * sin, pos.Y + right * sin + back * cos);
            slot = ClearOf(obs, slot, foot ? 0.8f : 2.5f);
            if (!foot)
                foreach ((int id, Vector2 p2) in cars)
                {
                    // vehicles keep 9 m apart: the younger gives way
                    float gap = Vector2.Distance(slot, p2);
                    if (id < b.Id && gap < 9) slot = p2 + (gap < 0.1f ? new Vector2(9, 0) : (slot - p2) / gap * 9);
                }
            BodyAt was = Placed.Has(b) ? Placed[b] : null;
            Vector2 p;
            float face;
            int stance = 0;
            if (ride is not null)
            {
                // to the truck it rides, then up on the bench
                int seat = u.Slot * tc.Bodies + info.Slot;
                (int lorry, BodyAt bed) = ride[seat % ride.Count];
                Vector2 at2 = new Vector2(bed.To.X, bed.To.Z);
                if (was is null || was.Ride == lorry || SimTime >= u.RideT || Vector2.Distance(new Vector2(was.To.X, was.To.Z), at2) < 4)
                {
                    Placed[b] = new BodyAt(bed.From, bed.To, bed.FromYaw, bed.Yaw, true, u.Id, u.Type, u.Side, 1, b.Id == rocket, bed.Yaw, 0, lorry, seat / ride.Count);
                    continue;
                }
                slot = at2;
            }
            if (was is null || (Vector2.Distance(new Vector2(was.To.X, was.To.Z), slot) > 6 * hm)) (p, face) = (slot, yaw);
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
                    if (fight) stance = u.Supp > 0.65f ? 2 : 1;
                    (p, face) = BodyStep(u.Type, new Vector2(was.From.X, was.From.Z), here, was.Yaw, slot, yaw, vmax, dt);
                }
            }
            Vector3 to = new Vector3(p.X, GroundY(Map, hm, p.X, p.Y), p.Y);
            float turret = face, gun = 0;
            if (u.Type is UnitType.Tank or UnitType.Art)
            {
                bool tank = u.Type == UnitType.Tank;
                (float wantT, float wantG) = laid ? GunLay(u.Type, to, layAt) : (face, tank ? 0 : 0.12f);
                turret = was is null ? face : TurnToward(was.Turret, wantT, (tank ? 0.7f : 0.4f) * dt);
                gun = was is null ? 0 : was.Gun + Math.Clamp(wantG - was.Gun, -0.25f * dt, 0.25f * dt);
            }
            BodyAt now = new BodyAt(was?.To ?? to, to, was?.Yaw ?? face, face, true, u.Id, u.Type, u.Side, stance, b.Id == rocket, turret, gun);
            Placed[b] = now;
            if (truck)
            {
                if (!trucks.TryGetValue(u.Id, out System.Collections.Generic.List<(int Body, BodyAt At)> two)) trucks[u.Id] = two = new System.Collections.Generic.List<(int Body, BodyAt At)>();
                two.Add((b.Id, now));
            }
        }
    }
}
