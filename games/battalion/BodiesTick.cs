// Phase 9: every body moves toward its place, on its own: soldiers walk and tanks drive there at their own pace (BodyStep), around the buildings in the way (NextWay). The
// dead are not among them any more (Fallen); the last of a squad's men left carries the rocket launcher, the first two the machine guns, so they change hands only when he falls.
//  Men riding their platoon's trucks (RidePhase) run to them, climb on and sit on the benches; off them, they spread out from where the trucks stand.
//  An infantry squad has a layout that never turns (SquadForm): loose on the march; in a fight (it fired or was hit lately, or sees an enemy within 18 hexes) a line facing the
//  enemy; holding a hex, its trench. Standing in a line each soldier finds himself cover near his station (FindCover): he keeps down behind it, steps out while he has a
//  round to fire, and steps back. In a trench he ducks, and stands up to fire.
//  A soldier who moves is on his feet: he crouches or lies down only where he stops. Pinned on the way, he drops where he is until it eases or he is left behind.
//  A squad that stands still a while marks out a trench (DigPlan) toward the enemy, or where he should come from (ThreatDir), and digs it deeper the longer it stays (TrenchStage).
//  Tanks and SPGs lay their turret and barrel on what they last fired at (GunLay) as fast as a turret turns, whatever the
//  hull does, and bring them back to the front when they have not fired for a while; their formation wheels at a tank's pace.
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
    System.Collections.Generic.HashSet<int> launching = new System.Collections.Generic.HashSet<int>(); // and those with a rocket waiting, or just gone
    foreach (Round r in Rounds)
    {
        if (r.Age < 0) loaded.Add(r.ShooterBody);
        if (r.Kind == "rocket" && r.Age < 0.7f) launching.Add(r.ShooterBody);
    }
    foreach (Round r in Launched)
    {
        if (r.Seq <= RoundsTaken) continue;
        loaded.Add(r.ShooterBody);
        if (r.Kind == "rocket") launching.Add(r.ShooterBody);
    }
    // the trenches by hex, and which squad has each hex (a squad standing in it: the first, should there be two)
    System.Collections.Generic.Dictionary<int, (Entity E, Dugout D)> dugs = new System.Collections.Generic.Dictionary<int, (Entity E, Dugout D)>();
    foreach ((Entity te, Dugout d) in Dugouts) dugs[d.Tile] = (te, d);
    System.Collections.Generic.Dictionary<int, int> holder = new System.Collections.Generic.Dictionary<int, int>();
    foreach (UnitState u in units.Values.OrderBy(v => v.Id)) if (u.Type == UnitType.Inf && !u.Moving && u.Ride < 0) holder.TryAdd(u.Tile, u.Id);
    // where the vehicles are, so that they keep apart, and the trucks of each truck unit, moved before their riders
    System.Collections.Generic.List<(int Id, Vector2 P)> cars = new System.Collections.Generic.List<(int Id, Vector2 P)>();
    foreach ((Entity b, BodyAt at) in Placed) if (at.Kind != UnitType.Inf) cars.Add((b.Id, new Vector2(at.To.X, at.To.Z)));
    System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<(int Body, BodyAt At)>> trucks = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<(int Body, BodyAt At)>>();
    float YawTo(Vector2 from, Vector2 to) => MathF.Atan2(to.X - from.X, from.Y - to.Y);
    foreach (UnitState u in units.Values.OrderBy(v => v.Type == UnitType.Log ? 0 : 1).ThenBy(v => v.Id))
    {
        if (IsPlayerT(u.Type)) continue;
        Entity e = new Entity(u.Id);
        ImmutableSortedDictionary<int, Contact> known = Contacts.Length > u.Side ? Contacts[u.Side] : ImmutableSortedDictionary<int, Contact>.Empty;
        Vector2 pos = UnitPos(Map, hm, u);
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
        Vector3 foeAt = foe is { } at ? new Vector3(at.X, GroundY(Map, hm, at.X, at.Y) + 1, at.Y) : Vector3.Zero;
        TypeCfg tc = c.Types[(int)u.Type];
        bool truck = u.Type == UnitType.Log;
        NetUnit[e] = new NetUnitView(u.Type, u.Side, pos.X, pos.Y, u.Strength, u.Supply, u.P.Kind, u.P.Node, u.P.Why, u.TrigName, u.Call, u.Assaulter,
            tc.MaxSupply > 0 ? (int)(u.Supply / tc.MaxSupply * tc.Rounds) : 0, tc.Rounds, truck ? u.Cargo : 0, truck ? c.LogCapacity * u.Fit / 100 : 0, u.Ride);
        if (!byPlatoon.TryGetValue(u.Id, out ImmutableArray<(Entity B, BodyInfo I)> bodies)) continue;
        // bodies keep up with the platoon and catch up when behind (m/s): a man with his kit runs 5 at best
        float vmax = foot ? 5 : tc.Speed * hm * c.Pace / tc.Road * 1.15f + 1;
        if (foot)
        {
            int rocket = bodies.Max(x => x.B.Id);
            int[] gunners = bodies.Length > 2 ? bodies.Select(x => x.B.Id).Order().Take(2).ToArray() : [];
            Arms ArmsOf(int id) => gunners.Contains(id) ? Arms.MachineGun : id != rocket ? Arms.Rifle : launching.Contains(id) ? Arms.Tube : Arms.RifleAndTube;
            System.Collections.Generic.List<(int Body, BodyAt At)> ride = u.Ride >= 0 && trucks.TryGetValue(u.Ride, out System.Collections.Generic.List<(int Body, BodyAt At)> under) ? under : null;

            // its trench, marked out or dug on
            Dugout dug = null;
            if (u.Ride < 0 && !u.Moving && holder[u.Tile] == u.Id)
            {
                bool dry = !Map.River[u.Tile];
                if (dugs.TryGetValue(u.Tile, out (Entity E, Dugout D) had))
                {
                    dug = had.D;
                    if (TrenchStage(u.Entrench) > dug.Stage) Dugouts[had.E] = dug = dug with { Stage = TrenchStage(u.Entrench) };
                }
                else if (u.Entrench >= 0.1f && dry)
                {
                    float front = fight ? YawTo(pos, foe.Value) : u.P.Aim >= 0 && u.P.Aim != u.Tile ? YawTo(pos, HexCenter(Map, hm, u.P.Aim)) : ThreatDir(Map, hm, Strategy.Territory, u.Side, pos);
                    Entity te = Spawn();
                    Dugouts[te] = dug = DigPlan(Map, hm, obs, u.Tile, HexCenter(Map, hm, u.Tile), front) with { Stage = TrenchStage(u.Entrench) };
                    dugs[u.Tile] = (te, dug);
                }
            }

            // its layout
            SquadForm was0 = Formed.Has(e) ? Formed[e] : null;
            Vector2 f2 = fight ? foe.Value : Vector2.Zero;
            System.Collections.Generic.List<Vector2> Loose(int mode, float turn)
            {
                // nobody goes in ruled rows
                System.Collections.Generic.List<Vector2> places = new System.Collections.Generic.List<Vector2>();
                float sin = MathF.Sin(turn), cos = MathF.Cos(turn);
                int perRow = mode == 1 ? 5 : 3;
                for (int i = 0; i < tc.Bodies; i++)
                {
                    int row = i / perRow;
                    float right = (i % perRow - (perRow - 1) / 2f + (mode == 1 && (row & 1) == 1 ? 0.5f : 0) + Jitter(u.Id * 16 + i, 1) * 1.1f) * tc.BodySpacing;
                    float back = (row - (mode == 1 ? 0 : 1) + Jitter(u.Id * 16 + i, 2) * 1.1f) * tc.BodySpacing;
                    // right = (cos, sin), back = (-sin, cos) for yaw measured clockwise from north (-z)
                    places.Add(new Vector2(pos.X + right * cos - back * sin, pos.Y + right * sin + back * cos));
                }
                return places;
            }
            int Shots(System.Collections.Generic.IEnumerable<Vector2> from, float up) => from.Count(q => ClearShot(Map, hm, obs, new Vector3(q.X, GroundY(Map, hm, q.X, q.Y) + up, q.Y), foeAt));
            bool works = true;
            if (dug is not null && fight)
                // they leave it only for an enemy in range whom they cannot fire at from it, and can from beside it
                works = dug.Stage > 0 && (was0 is not null && was0.Tile == dug.Tile && Vector2.Distance(was0.Foe, f2) < 0.1f * Vector2.Distance(f2, pos) + 5 ? was0.Works
                    : Vector2.Distance(f2, pos) > (tc.Range + 1) * hm || Shots(dug.Posts, 0.4f) >= Math.Min(2, dug.Posts.Length) || Shots(Loose(1, YawTo(pos, f2)), 1.4f) < 3);
            int mode = dug is not null && works ? 2 : fight ? 1 : 0;
            float toFoe = fight ? YawTo(pos, f2) : 0;
            // a line faces anew only for an enemy well off its front, so men do not run about as targets change
            float yaw = mode == 2 ? dug.Yaw : mode == 1 ? (was0 is { Mode: 1 } && MathF.Abs(WrapPi(toFoe - was0.Yaw)) < 0.6f ? was0.Yaw : toFoe) : was0?.Yaw ?? 0;
            bool same = was0 is not null && was0.Mode == mode && (mode != 2 || was0.Tile == dug.Tile) && (mode != 1 || was0.Yaw == yaw);
            SquadForm form = new SquadForm(mode, yaw, dug?.Tile ?? -1, works == was0?.Works && was0.Tile == (dug?.Tile ?? -1) && Vector2.Distance(was0.Foe, f2) < 0.1f * Vector2.Distance(f2, pos) + 5 ? was0.Foe : f2, works);
            if (form != was0) Formed[e] = form;
            System.Collections.Generic.List<Vector2> stations = new System.Collections.Generic.List<Vector2>();
            if (mode == 2) stations.AddRange(dug.Posts);
            else stations.AddRange(Loose(mode, mode == 1 ? yaw : 0));
            if (!same || bodies.Any(x => !Station.Has(x.B)))
            {
                System.Collections.Generic.Dictionary<int, int> got = Allot(bodies.Select(x => (x.B.Id, Placed.Has(x.B) ? new Vector2(Placed[x.B].To.X, Placed[x.B].To.Z) : pos)).ToList(), stations);
                foreach ((Entity b, BodyInfo _) in bodies) Station[b] = got[b.Id];
            }

            System.Collections.Generic.List<Vector2> covers = new System.Collections.Generic.List<Vector2>();
            foreach ((Entity b, BodyInfo info) in bodies.OrderBy(x => x.I.Slot))
            {
                int mine = Station[b] % stations.Count;
                Arms arms = ArmsOf(b.Id);
                BodyAt was = Placed.Has(b) ? Placed[b] : null;
                Vector2? lorryAt = null;
                if (ride is not null)
                {
                    // to the truck it rides, then up on the bench
                    int seat = u.Slot * tc.Bodies + info.Slot;
                    (int lorry, BodyAt bed) = ride[seat % ride.Count];
                    lorryAt = new Vector2(bed.To.X, bed.To.Z);
                    if (was is null || was.Ride == lorry || SimTime >= u.RideT || Vector2.Distance(new Vector2(was.To.X, was.To.Z), lorryAt.Value) < 4)
                    {
                        Placed[b] = new BodyAt(bed.From, bed.To, bed.FromYaw, bed.Yaw, true, u.Id, u.Type, u.Side, 1, arms, bed.Yaw, 0, lorry, seat / ride.Count);
                        continue;
                    }
                }
                Vector2 slot = lorryAt ?? (mode == 2 ? stations[mine] : FreeSpot(obs, stations[mine], 0.8f));
                Vector2 here = was is null ? slot : new Vector2(was.To.X, was.To.Z);
                bool put = was is null || Vector2.Distance(here, slot) > 6 * hm; // hopelessly behind: it is put there
                if (put) here = slot;
                bool fire = loaded.Contains(b.Id);
                Vector2 go = slot;
                int stance = 0; // once he is there
                float look = yaw;
                if (lorryAt is null && mode == 2)
                {
                    // in the trench: down, up to fire; with no enemy about, a third of them on watch. Until it is deep they have to lie or crouch in it.
                    (int down, int up) = dug.Stage switch { 0 => (1, 1), 1 => (2, 1), 2 => (u.Supp > 0.4f ? 2 : 1, 0), _ => (1, 0) };
                    stance = fire || (!fight && mine % 3 == 1) ? up : down;
                    Vector2 toward = fight ? f2 : slot + new Vector2(MathF.Sin(yaw), -MathF.Cos(yaw)) * 300;
                    CoverSpot spot = Covering.Has(b) ? Covering[b] : null;
                    CoverSpot want = new CoverSpot(slot, slot, down, up, slot, spot is not null && Vector2.Distance(spot.Foe, toward) < 5 ? spot.Foe : toward, TrenchDepth(dug.Stage));
                    if (spot != want) Covering[b] = want;
                    if (fight) look = YawTo(slot, f2);
                }
                else if (lorryAt is null && mode == 1 && !u.Moving)
                {
                    CoverSpot spot = Covering.Has(b) ? Covering[b] : null;
                    if (spot is null || spot.Drop > 0 || Vector2.Distance(spot.Slot, slot) > 6 || Vector2.Distance(spot.Foe, f2) > 0.15f * Vector2.Distance(f2, slot) + 5)
                        Covering[b] = spot = FindCover(Map, hm, obs, slot, foeAt, b.Id, b.Id == rocket, covers);
                    covers.Add(spot.Hide);
                    go = fire ? spot.Peek : spot.Hide;
                    stance = fire ? spot.PeekStance : spot.Stance;
                    look = YawTo(here, f2);
                }
                else
                {
                    if (Covering.Has(b)) Covering.Remove(b);
                    if (!u.Moving && lorryAt is null) stance = 1;
                    if (u.Moving && fight && u.Supp > 0.65f && Vector2.Distance(here, slot) < 25) (go, stance, look) = (here, fire ? 1 : 2, YawTo(here, f2)); // pinned
                }
                (Vector2 way, float left) = Vector2.Distance(here, go) < 0.25f ? (here, 0) : NextWay(obs, here, go, 0.45f);
                (Vector2 p, float face) = BodyStep(u.Type, here, here, was?.Yaw ?? look, way, look, vmax, dt, left);
                if (Vector2.Distance(p, here) > 0.02f) stance = 0;
                float y = GroundY(Map, hm, p.X, p.Y);
                if (dugs.Count > 0 && dugs.TryGetValue(HexAt(Map, hm, p.X, p.Y), out (Entity E, Dugout D) hole)) y -= TrenchDrop(hole.D, p);
                Vector3 to = new Vector3(p.X, y, p.Y);
                Placed[b] = new BodyAt(put ? to : was.To, to, was?.Yaw ?? face, face, true, u.Id, u.Type, u.Side, stance, arms, face, 0);
            }
            continue;
        }

        // vehicles
        float heading = Heading(Map, hm, u, known);
        float lie = FormYaw.Has(e) ? TurnToward(FormYaw[e], heading, 0.8f * dt) : heading;
        if (!FormYaw.Has(e) || FormYaw[e] != lie) FormYaw[e] = lie;
        (float s, float o) = (MathF.Sin(lie), MathF.Cos(lie));
        bool laid = SimTime - u.LastFired < (u.Type == UnitType.Art ? 60 : 40) && (u.Type == UnitType.Art ? u.AimTile >= 0 : foe is not null);
        Vector3 layAt = foeAt;
        if (laid && u.Type == UnitType.Art) { Vector2 h = HexCenter(Map, hm, u.AimTile); layAt = new Vector3(h.X, GroundY(Map, hm, h.X, h.Y), h.Y); }
        int n = 0;
        foreach ((Entity b, BodyInfo _) in bodies.OrderBy(x => x.I.Slot))
        {
            int row = n / 2;
            float right = (n % 2 - 0.5f + Jitter(b.Id, 1) * 0.3f) * tc.BodySpacing;
            float back = (row + Jitter(b.Id, 2) * 0.3f) * tc.BodySpacing;
            n++;
            Vector2 slot = FreeSpot(obs, new Vector2(pos.X + right * o - back * s, pos.Y + right * s + back * o), 2.5f);
            foreach ((int id, Vector2 p2) in cars)
            {
                // vehicles keep 9 m apart: the younger gives way
                float gap = Vector2.Distance(slot, p2);
                if (id < b.Id && gap < 9) slot = FreeSpot(obs, p2 + (gap < 0.1f ? new Vector2(9, 0) : (slot - p2) / gap * 9), 2.5f);
            }
            BodyAt was = Placed.Has(b) ? Placed[b] : null;
            Vector2 p;
            float face;
            bool put = was is null || Vector2.Distance(new Vector2(was.To.X, was.To.Z), slot) > 6 * hm;
            if (put) (p, face) = (slot, lie);
            else
            {
                Vector2 here = new Vector2(was.To.X, was.To.Z);
                (Vector2 way, float left) = NextWay(obs, here, slot, 2);
                (p, face) = BodyStep(u.Type, new Vector2(was.From.X, was.From.Z), here, was.Yaw, way, lie, vmax, dt, left);
                if (InWall(obs, p, 1.7f)) p = FreeSpot(obs, p, 1.7f); // it slides along the wall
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
            BodyAt now = new BodyAt(put ? to : was.To, to, was?.Yaw ?? face, face, true, u.Id, u.Type, u.Side, 0, Arms.Rifle, turret, gun);
            Placed[b] = now;
            if (truck)
            {
                if (!trucks.TryGetValue(u.Id, out System.Collections.Generic.List<(int Body, BodyAt At)> two)) trucks[u.Id] = two = new System.Collections.Generic.List<(int Body, BodyAt At)>();
                two.Add((b.Id, now));
            }
        }
    }
}
