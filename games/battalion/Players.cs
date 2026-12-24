// Every frame: connected clients become player soldiers at the start (and leave when they disconnect); their positions
// come from their clients; they mount the vehicle (first in drives, the next takes the turret) and dismount; the hits they
// report wait in Shots for the next fire phase; their rangefinder marks go out to every client; what their debug cameras select is noted (Inspecting). They board the dropship (E
// near it, or climbing in at a door), take its cockpit, door guns or benches, and leave it by stepping out of a door; its pilot
// flies it, and with nobody at the controls it settles to the ground.
void Players(ImmutableArray<NetClient> Clients)
{
    if (Map.N == 0) return;
    Config c = Settings;
    float hm = c.HexMeters;
    long seq = ShotSeq;
    ImmutableArray<PlayerShot>.Builder shots = Shots.Where(s => s.Seq > ShotsDone).ToImmutableArray().ToBuilder();
    ImmutableSortedDictionary<int, Entity>.Builder byClient = ImmutableSortedDictionary.CreateBuilder<int, Entity>();
    ImmutableSortedDictionary<int, int>.Builder inspect = Inspecting.ToBuilder();
    foreach ((Entity e, int cid) in Client) byClient[cid] = e;
    Entity veh = new Entity(-1);
    foreach ((Entity e, UnitType ty) in Unit) if (ty == UnitType.Ifv) { veh = e; break; }
    bool hasVeh = veh.Id >= 0 && Crew.Has(veh);
    CrewState crew = hasVeh ? Crew[veh] : new CrewState(-1, -1);
    VehicleState vs = hasVeh && Vehicle.Has(veh) ? Vehicle[veh] : new VehicleState(default, 0, 0, 0);
    bool vehDown = hasVeh && (Combat[veh].DownUntil >= 0 || Strength[veh] <= 0);
    if (vehDown) crew = new CrewState(-1, -1);
    if (vehDown && SimTime >= Combat[veh].DownUntil - 1)
    {
        // the wreck is replaced by a new vehicle at the start, not where it was destroyed
        Vector2 sp = HexCenter(Map, hm, StartTile(Map));
        vs = new VehicleState(new Vector3(sp.X + 12, 0, sp.Y), 0, 0, 0);
        Tile[veh] = StartTile(Map);
    }
    Entity craft = new Entity(-1);
    foreach ((Entity e, CraftState _) in Craft) { craft = e; break; }
    bool hasCraft = craft.Id >= 0 && Stations.Has(craft);
    CraftState cs = hasCraft ? Craft[craft] : new CraftState(default, default, 0, 0, 0, 0, 0, 0, 0);
    CraftSeats st = hasCraft ? Stations[craft] : new CraftSeats(-1, -1, -1);
    Arsenal ars = hasCraft && Munitions.Has(craft) ? Munitions[craft] : FullArsenal(c);
    bool craftOk = hasCraft && ars.Hp > 0; // a lost gunship takes nobody aboard until its replacement comes
    // landed at home: loading and repairs, and the wounded it brought back get up
    bool atHome = craftOk && cs.Position.Y - CraftGround(Map, hm, cs.Position, cs.Yaw) < 3 && Vector2.Distance(new Vector2(cs.Position.X, cs.Position.Z), CraftHome(Map, hm)) < c.ResupplyRadius;
    int leader = -1; // the first who chose to lead the squad
    foreach (NetClient nc in Clients) if (nc.Kit == "leader") { leader = nc.Id; break; }
    ImmutableSortedDictionary<int, float>.Builder spotted = Spotted.ToBuilder();
    ImmutableArray<Stroke>.Builder strokes = Strokes.ToBuilder();
    ImmutableArray<string>.Builder notes = ImmutableArray.CreateBuilder<string>();
    bool Near(PlayerPose a, Vector3 p, int seat, float r) => (a.Seat == 0) == (seat == 0) && Vector3.Distance(a.Position, p) < r; // on foot both, or both aboard
    ImmutableArray<Vector3>.Builder flares = Flares.ToBuilder();
    int redUnit = -1; // who gets the kill when the gunship goes down with men aboard
    foreach ((Entity e, UnitType ty) in Unit) if (Side.Has(e) && Side[e] == 1 && Strength[e] > 0) { redUnit = e.Id; break; }
    ImmutableHashSet<int> ids = Clients.Select(x => x.Id).ToImmutableHashSet();
    foreach ((int cid, Entity e) in byClient)
    {
        if (ids.Contains(cid)) continue;
        Destroy(e);
        if (crew.Driver == cid) crew = crew with { Driver = -1 };
        if (crew.Gunner == cid) crew = crew with { Gunner = -1 };
        st = Vacate(st, cid);
    }
    int start = StartTile(Map);
    foreach (NetClient ci in Clients)
    {
        if (!byClient.TryGetValue(ci.Id, out Entity e))
        {
            e = Spawn();
            UnitId[e] = e.Id;
            Unit[e] = UnitType.Player;
            Side[e] = 0;
            Tile[e] = start;
            Strength[e] = 100;
            Supply[e] = 0;
            Motion[e] = new MotionState();
            Plan[e] = new PlanState { Kind = "player", Node = "PLAYER", Why = "player soldier" };
            Mind[e] = new MindState();
            Combat[e] = new CombatState();
            Senses[e] = new SensesState();
            Wounds[e] = new WoundsState();
            Logi[e] = new LogiState();
            Client[e] = ci.Id;
        }
        else if (ci.Position != default)
        {
            Vector3 at = Pose.Has(e) && Pose[e].Seat >= 3 && hasCraft ? cs.Position : ci.Position; // aboard: where the dropship is
            Tile[e] = HexAt(Map, hm, at.X, at.Z);
        }
        if (Mind.Has(e) && Mind[e].Call != ci.Name) Mind[e] = Mind[e] with { Call = ci.Name }; // the event log names him
        bool down = Combat.Has(e) && Combat[e].DownUntil >= 0;
        bool wasDown = NetPlayer.Has(e) && NetPlayer[e].Down;
        bool bleeding = !down && Combat.Has(e) && Combat[e].BleedUntil >= 0; // downed: lying there, fighting on, bleeding out
        string kit = ci.Kit is "mg" or "at" or "medic" or "shield" or "sniper" ? ci.Kit : ci.Kit == "leader" && ci.Id == leader ? "leader" : "rifle";
        if (!Kit.Has(e) || Kit[e] != kit) Kit[e] = kit;
        if (down || bleeding)
        {
            if (crew.Driver == ci.Id) crew = crew with { Driver = -1 };
            if (crew.Gunner == ci.Id) crew = crew with { Gunner = -1 };
            st = Vacate(st, ci.Id);
        }
        int seat = crew.Driver == ci.Id ? 1 : crew.Gunner == ci.Id ? 2 : st.Pilot == ci.Id ? 3 : st.GunL == ci.Id ? 4 : st.GunR == ci.Id ? 5 : st.Chin == ci.Id ? 8 : 0;
        if (seat == 0 && hasCraft && !down && Pose.Has(e) && Pose[e].Seat is 6 or 7) seat = Pose[e].Seat; // still aboard, standing or seated
        if (bleeding && seat >= 6 && craftOk)
        {
            // carried aboard the gunship the wounded stop bleeding, and get up when it lands at home
            CombatState cb = Combat[e];
            if (atHome)
            {
                Strength[e] = 100;
                Combat[e] = cb with { BleedUntil = -1 };
                bleeding = false;
                notes.Add($"t{SimTime:0} {ci.Name} is back on his feet (medevac)");
            }
            else if (cb.BleedUntil < SimTime + 20) Combat[e] = cb with { BleedUntil = SimTime + 20 };
        }
        int before = seat; // what the client's state below was reported from (a seat taken this frame reports from the next)
        LaserMark mark = Laser.Has(e) ? Laser[e] : new LaserMark(0, default, default, 0);
        foreach (ClientAction a in ci.Actions)
        {
            switch (a.Kind)
            {
                case "inspect":
                    if (a.Target < 0) inspect.Remove(ci.Id); else inspect[ci.Id] = (int)a.Target;
                    break;
                case "ping":
                    if (down || (seat != 0 && seat != 6)) break;
                    Ping[e] = new PingMark((Ping.Has(e) ? Ping[e].Seq : 0) + 1, a.Point);
                    if (a.Target >= 0 && (Body.Has(new Entity((int)a.Target)) || Drill.Has(new Entity((int)a.Target)) || FlakGuns.Has(new Entity((int)a.Target)))) spotted[(int)a.Target] = SimTime; // a ping on an enemy spots him
                    break;
                case "laser":
                    if (down || bleeding || (seat != 0 && seat != 6)) break;
                    mark =new LaserMark(mark.Seq + 1, a.Point - a.Direction * a.Value, a.Point, a.Value);
                    Laser[e] = mark;
                    break;
                case "mount":
                    if (!hasVeh || vehDown || down || bleeding || seat != 0) break;
                    if (crew.Driver < 0) { crew = crew with { Driver = ci.Id }; seat = 1; }
                    else if (crew.Gunner < 0) { crew = crew with { Gunner = ci.Id }; seat = 2; }
                    break;
                case "dismount":
                    if (seat == 1) crew = crew with { Driver = -1 };
                    if (seat == 2) crew = crew with { Gunner = -1 };
                    if (seat <= 2) seat = 0;
                    break;
                case "board":
                    if (!craftOk || down || bleeding || seat != 0) break;
                    seat = 6;
                    // the wounded man he is dragging comes aboard with him, onto the floor of the bay
                    foreach ((Entity pe, int by) in Dragger)
                        if (by == ci.Id && Pose.Has(pe)) { Pose[pe] = Pose[pe] with { Seat = 7 }; Dragger.Remove(pe); break; }
                    break;
                case "seat":
                {
                    // aboard: take the cockpit (3), a door gun (4, 5), the chin gun (8), a bench (7), or stand up (6), if that station is free
                    if (!craftOk || down || bleeding || seat < 3) break;
                    int want = (int)a.Value;
                    bool free = want switch { 3 => st.Pilot < 0, 4 => st.GunL < 0, 5 => st.GunR < 0, 8 => st.Chin < 0, 6 or 7 => true, _ => false };
                    if (!free) break;
                    st = Vacate(st, ci.Id);
                    st = want switch { 3 => st with { Pilot = ci.Id }, 4 => st with { GunL = ci.Id }, 5 => st with { GunR = ci.Id }, 8 => st with { Chin = ci.Id }, _ => st };
                    seat = want;
                    break;
                }
                case "leave":
                    // out of a door
                    if (seat < 3 || bleeding) break;
                    st = Vacate(st, ci.Id);
                    seat = 0;
                    break;
                case "cheatdown":
                    // testing: allowed with cheats, or in the UI area (a bot showing the downed markers)
                    if (!(c.Cheats || Vector2.Distance(new Vector2(ci.Position.X, ci.Position.Z), new Vector2(Drills.Ux, Drills.Uz)) < 80) || down || bleeding) break;
                    Strength[e] = c.DownedHp;
                    Combat[e] = Combat[e] with { BleedUntil = SimTime + c.BleedSeconds };
                    break;
                case "spot":
                    // an enemy this player sees: every helmet shows him for a while
                    if (down) break;
                    if (Body.Has(new Entity((int)a.Target)) || Drill.Has(new Entity((int)a.Target)) || FlakGuns.Has(new Entity((int)a.Target))) spotted[(int)a.Target] = SimTime;
                    break;
                case "revive":
                {
                    // a medic beside a downed squad mate (Target: his client) gets him up
                    if (down || bleeding || kit != "medic" || !byClient.TryGetValue((int)a.Target, out Entity pt) || !Combat.Has(pt)) break;
                    if (Combat[pt].BleedUntil < 0 || Combat[pt].DownUntil >= 0 || !Pose.Has(pt) || !Near(Pose[pt], ci.Position, seat, c.ReviveRange)) break;
                    Strength[pt] = c.ReviveHp;
                    Combat[pt] = Combat[pt] with { BleedUntil = -1 };
                    if (Dragger.Has(pt)) Dragger.Remove(pt);
                    notes.Add($"t{SimTime:0} {ci.Name} got {(NetPlayer.Has(pt) ? NetPlayer[pt].Name : "a man")} up");
                    break;
                }
                case "drag":
                {
                    // take hold of a downed squad mate (Target: his client) and drag him; -1 lets go
                    foreach ((Entity pe, int by) in Dragger) if (by == ci.Id) { Dragger.Remove(pe); break; }
                    if (a.Target < 0 || down || bleeding || seat != 0 || !byClient.TryGetValue((int)a.Target, out Entity pt) || !Combat.Has(pt)) break;
                    if (Combat[pt].BleedUntil < 0 || Combat[pt].DownUntil >= 0 || Dragger.Has(pt) || !Pose.Has(pt) || !Near(Pose[pt], ci.Position, seat, c.DragRange)) break;
                    Dragger[pt] = ci.Id;
                    break;
                }
                case "draw":
                {
                    // a point of a line on the hologram map: Target which of his strokes, Value 0 starts it
                    int idx = -1;
                    for (int i = 0; i < strokes.Count; i++) if (strokes[i].Client == ci.Id && strokes[i].Id == (int)a.Target) idx = i;
                    if (idx < 0 || a.Value == 0)
                    {
                        if (idx >= 0) strokes.RemoveAt(idx);
                        if (strokes.Count(s => s.Client == ci.Id) >= 12)
                            for (int i = 0; i < strokes.Count; i++) if (strokes[i].Client == ci.Id) { strokes.RemoveAt(i); break; }
                        if (strokes.Count >= 80) strokes.RemoveAt(0);
                        strokes.Add(new Stroke(ci.Id, (int)a.Target, [a.Point], SimTime));
                    }
                    else if (strokes[idx].Pts.Length < 240) strokes[idx] = strokes[idx] with { Pts = strokes[idx].Pts.Add(a.Point), T = SimTime };
                    break;
                }
                case "clear":
                    for (int i = strokes.Count - 1; i >= 0; i--) if (strokes[i].Client == ci.Id) strokes.RemoveAt(i);
                    break;
                case "spend":
                    // the pilot or the chin gunner fired: chin gun rounds (Target 0, Value how many), a rocket (1) or a flare (2)
                    if (seat is not (3 or 8) || !craftOk) break;
                    if (a.Target == 0) ars = ars with { Chin = Math.Max(0, ars.Chin - (int)a.Value) };
                    if (a.Target == 1) ars = ars with { Rockets = Math.Max(0, ars.Rockets - 1) };
                    if (a.Target == 2 && ars.Flares > 0) { ars = ars with { Flares = ars.Flares - 1 }; flares.Add(cs.Position + new Vector3(0, -2, 0)); }
                    break;
                case "rocket":
                case "hit":
                case "cannon":
                {
                    if (down) break;
                    Entity te = new Entity((int)a.Target);
                    float bullet = kit == "sniper" && seat == 0 ? c.SniperDamage : c.RifleDamage;
                    if (FlakGuns.Has(te))
                    {
                        // a flak gun: only cannon rounds and rockets hurt it
                        if (a.Kind != "hit") FlakGuns[te] = FlakGuns[te] with { Hp = FlakGuns[te].Hp - (a.Kind == "rocket" ? c.RocketDamage : c.CannonDamage) };
                        break;
                    }
                    if (Drill.Has(te))
                    {
                        // a man of the killhouse (those of the UI area take no harm)
                        DrillMan dm = Drill[te];
                        if (dm.Site == "kill" && dm.DeadAt < 0) Drill[te] = dm with { Hp = dm.Hp - (a.Kind == "rocket" ? c.RocketDamage : a.Kind == "cannon" ? c.CannonDamage : bullet) };
                        break;
                    }
                    int unit = -1, body = -1;
                    if (Body.Has(te)) { unit = Body[te].Platoon; body = te.Id; }
                    else if (UnitId.Has(te)) unit = te.Id;
                    if (unit < 0) break;
                    bool cannon = a.Kind is "cannon" or "rocket";
                    int shooter = cannon && seat == 2 && hasVeh ? veh.Id : e.Id;
                    shots.Add(new PlayerShot(++seq, shooter, unit, body, a.Kind == "rocket" ? c.RocketDamage : cannon ? c.CannonDamage : bullet, cannon, SimTime,
                        seat >= 3 && Units.Has(e) ? Units[e] : null));
                    break;
                }
            }
        }
        if (seat == 1 && hasVeh)
        {
            vs = vs with { Position = ci.Position, Yaw = ci.Yaw };
            Tile[veh] = HexAt(Map, hm, ci.Position.X, ci.Position.Z);
        }
        if (seat == 2 && hasVeh) vs = vs with { TurretYaw = ci.AimYaw, TurretPitch = ci.AimPitch };
        if (seat == 3 && before == 3 && hasCraft && Vector3.Distance(ci.Position, cs.Position) < 100) cs = cs with { Position = ci.Position, Velocity = ci.Velocity, Yaw = ci.Yaw, Pitch = ci.Pitch, Roll = ci.Roll };
        if (seat == 4 && before == 4 && hasCraft) cs = cs with { GunLYaw = ci.AimYaw, GunLPitch = ci.AimPitch };
        if (seat == 5 && before == 5 && hasCraft) cs = cs with { GunRYaw = ci.AimYaw, GunRPitch = ci.AimPitch };
        if (seat == 8 && before == 8 && hasCraft) cs = cs with { ChinYaw = ci.AimYaw, ChinPitch = ci.AimPitch };
        Pose[e] = new PlayerPose(ci.Position, ci.Yaw, ci.Pitch, seat, seat == 0 ? ci.Stance : 0);
        float health = Strength.Has(e) ? Strength[e] : 100;
        NetPlayer[e] = new NetPlayerView(ci.Id, ci.Name, ci.Position.X, ci.Position.Y, ci.Position.Z, ci.Yaw, ci.Pitch, health, down, seat, hasVeh ? veh.Id : -1, mark, Ping.Has(e) ? Ping[e] : new PingMark(0, default),
            bleeding ? MathF.Max(0, Combat[e].BleedUntil - SimTime) : -1, Dragger.Has(e) ? Dragger[e] : -1, kit, kit == "leader", seat == 0 ? ci.Stance : 0);
    // the practice areas by the start: laid out for each battlefield, their men put there
    if (Drills.Seed != Map.Seed || Drill.Count == 0)
    {
        foreach ((Entity d, DrillMan dm) in Drill)
        {
            if (dm.Corpse >= 0) Destroy(new Entity(dm.Corpse));
            Destroy(d);
        }
        Vector2 pad = CraftHome(Map, hm);
        Vector2 startAt = HexCenter(Map, hm, start);
        Vector2 respawnAt = pad + new Vector2(-100, 0);
        int kt = DrillSpot(Map, hm, start, [pad, respawnAt], 45, 110, 45);
        if (kt < 0) kt = DrillSpot(Map, hm, start, [pad, respawnAt], 45, 190, 45);
        Vector2 k = kt >= 0 ? HexCenter(Map, hm, kt) : startAt + new Vector2(80, 0);
        int ut = DrillSpot(Map, hm, start, [pad, respawnAt, k], 60, 170, 70);
        Vector2 u = ut >= 0 ? HexCenter(Map, hm, ut) : startAt + new Vector2(60, -120);
        Drills = new DrillLayout(Map.Seed, k.X, k.Y, u.X, u.Y, pad.X, pad.Y, KillhouseWalls(k.X, k.Y));
        Vector2[] rooms = [new(-18, -10), new(-12, -4), new(0, -11), new(16, -12), new(20, -4), new(-18, 8), new(-5, 5), new(6, 11), new(18, 10)];
        foreach (Vector2 r in rooms)
        {
            Entity d = Spawn();
            Vector2 p = k + r;
            Drill[d] = new DrillMan("kill", new Vector3(p.X, GroundY(Map, hm, p.X, p.Y), p.Y), MathF.Atan2(-r.X, r.Y), 100, -1, -1, 0, -1, Map.Seed);
        }
        for (int i = 0; i < 4; i++)
        {
            Entity d = Spawn();
            Vector2 p = u + new Vector2(-15 + i * 10, -70);
            Drill[d] = new DrillMan("ui", new Vector3(p.X, GroundY(Map, hm, p.X, p.Y), p.Y), MathF.PI, 100, -1, -1, 0, -1, Map.Seed);
        }
        KillhouseEmpty = SimTime;
    }
    {
        DrillLayout dl = Drills;
        bool Inside(Vector3 p, float margin) => MathF.Abs(p.X - dl.Kx) < 24 + margin && MathF.Abs(p.Z - dl.Kz) < 16 + margin;
        // one man to a spot, of this battlefield's layout (a layout laid twice before the first was seen left doubles)
        System.Collections.Generic.HashSet<(string, float, float)> kept = new System.Collections.Generic.HashSet<(string, float, float)>();
        System.Collections.Generic.HashSet<int> gone = new System.Collections.Generic.HashSet<int>();
        foreach ((Entity d, DrillMan dm) in Drill)
            if (dm.Seed != dl.Seed || !kept.Add((dm.Site, dm.Home.X, dm.Home.Z)))
            {
                gone.Add(d.Id);
                if (dm.Corpse >= 0) Destroy(new Entity(dm.Corpse));
                if (Placed.Has(d)) Placed.Remove(d);
                Destroy(d);
            }
        // the players in the killhouse who can be shot at: on their feet, on foot
        System.Collections.Generic.List<(Entity E, Vector3 P)> inside = new System.Collections.Generic.List<(Entity E, Vector3 P)>();
        bool anyone = false;
        foreach ((Entity pe, PlayerPose pp) in Pose)
        {
            if (pp.Seat != 0 || !Inside(pp.Position, 2) || !Combat.Has(pe) || Combat[pe].DownUntil >= 0) continue;
            anyone = true;
            if (Combat[pe].BleedUntil < 0) inside.Add((pe, pp.Position));
        }
        // the house fills up again once, 2 s after the last player in it has left (-1: someone is in it, -2: filled since); men shot from outside
        // (from the gunship) stay down 30 s
        if (anyone) KillhouseEmpty = -1;
        else if (KillhouseEmpty == -1) KillhouseEmpty = SimTime;
        bool refill = !anyone && KillhouseEmpty >= 0 && SimTime - KillhouseEmpty > 2;
        if (refill) KillhouseEmpty = -2;
        ImmutableArray<DrillShot>.Builder fired = DrillShots.Where(x => SimTime - x.T < 2.5f).ToImmutableArray().ToBuilder();
        // bolts reaching where they were aimed: a hit if the player is still there (within 0.45 m of its line) and no force field is in the way
        for (int si = 0; si < fired.Count; si++)
        {
            DrillShot s = fired[si];
            if (s.Done || SimTime < s.Arrive) continue;
            Vector3 dir = Vector3.Normalize(s.To - s.From);
            Vector3 at = s.From + dir * ((s.Arrive - s.T) * 120 + 1.5f);
            Vector3 end = s.To;
            bool blocked = false, hit = false;
            float nearest = 2;
            foreach ((Entity se, PlayerPose sp) in Pose)
            {
                if (sp.Seat != 0 || !Kit.Has(se) || Kit[se] != "shield" || !Combat.Has(se) || Combat[se].BleedUntil >= 0 || Combat[se].DownUntil >= 0) continue;
                float sh = ShieldHit(sp.Position, s.From, at);
                if (sh >= 0 && sh < nearest) { nearest = sh; blocked = true; end = Vector3.Lerp(s.From, at, sh); }
            }
            Entity pe = new Entity(s.Target);
            if (!blocked && Pose.Has(pe) && Combat.Has(pe) && Combat[pe].BleedUntil < 0 && Combat[pe].DownUntil < 0 && Pose[pe].Seat == 0)
            {
                Vector3 chest = Pose[pe].Position + new Vector3(0, ChestUp(Pose[pe].Stance), 0);
                float along = Vector3.Dot(chest - s.From, dir);
                Vector3 off = chest - (s.From + dir * along);
                if (along > 0 && along < (s.Arrive - s.T) * 120 + 3 && off.Length() < 0.45f) { hit = true; end = s.From + dir * along; }
            }
            fired[si] = s with { Done = true, Hit = hit, To = end };
            if (!hit) continue;
            float left = (Strength.Has(pe) ? Strength[pe] : 100) - 25;
            if (left <= 1)
            {
                // killed in the killhouse: no bleeding out there, straight back (the client puts him at its door)
                Strength[pe] = c.DownedHp;
                Combat[pe] = Combat[pe] with { BleedUntil = SimTime };
                notes.Add($"t{SimTime:0} Blue {(NetPlayer.Has(pe) ? NetPlayer[pe].Name : "player")} down by Red killhouse");
            }
            else Strength[pe] = left;
        }
        foreach ((Entity d, DrillMan dm0) in Drill)
        {
            if (gone.Contains(d.Id)) continue;
            DrillMan dm = dm0;
            if (dm.Site == "kill")
            {
                if ((refill && (dm.Hp < 100 || dm.DeadAt >= 0)) || (!anyone && dm.DeadAt >= 0 && SimTime - dm.DeadAt > 30))
                {
                    if (dm.Corpse >= 0) Destroy(new Entity(dm.Corpse));
                    dm = dm with { Hp = 100, DeadAt = -1, SeenAt = -1, Corpse = -1 };
                }
                if (dm.Hp <= 0 && dm.DeadAt < 0)
                {
                    // he falls where he stood
                    Entity body = Spawn();
                    Fallen[body] = new FallenAt(dm.Home.X, dm.Home.Z, dm.Yaw, dm.Yaw, UnitType.Inf, 1, Arms.Rifle, SimTime);
                    dm = dm with { DeadAt = SimTime, Corpse = body.Id };
                }
                if (dm.DeadAt < 0)
                {
                    // the nearest player he can see inside: he turns to him, and after a moment fires
                    Vector3 eye = dm.Home + new Vector3(0, 1.5f, 0);
                    (Entity E, Vector3 P) target = default;
                    float bestD = float.MaxValue;
                    foreach ((Entity pe, Vector3 pp) in inside)
                    {
                        float dd = Vector3.Distance(pp, dm.Home);
                        if (dd < bestD && DrillSees(dl.Walls, new Vector2(dm.Home.X, dm.Home.Z), new Vector2(pp.X, pp.Z))) { bestD = dd; target = (pe, pp); }
                    }
                    if (bestD < float.MaxValue)
                    {
                        float yaw = MathF.Atan2(target.P.X - dm.Home.X, dm.Home.Z - target.P.Z);
                        dm = dm with { Yaw = yaw, SeenAt = dm.SeenAt < 0 ? SimTime : dm.SeenAt };
                        if (SimTime - dm.SeenAt > 0.7f && SimTime >= dm.NextShot)
                        {
                            long key = (long)(SimTime * 1000) + d.Id * 7919L;
                            bool hit = Hash01(key, 1) < 0.4f;
                            Vector3 aim = target.P + new Vector3(0, ChestUp(Pose.Has(target.E) ? Pose[target.E].Stance : 0), 0);
                            Vector3 to = hit ? aim : aim + new Vector3(Hash01(key, 2) * 2 - 1, Hash01(key, 3) * 1.5f - 0.5f, Hash01(key, 4) * 2 - 1) * 1.5f;
                            float dist = Vector3.Distance(eye, to);
                            fired.Add(new DrillShot(SimTime, eye, eye + Vector3.Normalize(to - eye) * (dist + 40), false, target.E.Id, SimTime + dist / 120, false));
                            dm = dm with { NextShot = SimTime + 0.45f + Hash01(key, 5) * 0.4f };
                        }
                    }
                    else if (dm.SeenAt >= 0) dm = dm with { SeenAt = -1 };
                }
            }
            if (dm != dm0) Drill[d] = dm;
            // standing: drawn and shot like a Red soldier; fallen: gone from there
            if (dm.DeadAt >= 0) { if (Placed.Has(d)) Placed.Remove(d); continue; }
            BodyAt want = new BodyAt(dm.Home, dm.Home, dm.Yaw, dm.Yaw, true, 0, UnitType.Inf, 1, 0, Arms.Rifle, dm.Yaw, 0);
            if (!Placed.Has(d) || Placed[d] != want) Placed[d] = want;
        }
        if (!fired.SequenceEqual(DrillShots)) DrillShots = fired.ToImmutable();
    }
    }
    if (hasVeh)
    {
        Crew[veh] = crew;
        Vehicle[veh] = vs;
        NetVehicle[veh] = new NetVehicleView(vs.Position.X, vs.Position.Y, vs.Position.Z, vs.Yaw, vs.TurretYaw, vs.TurretPitch, Strength[veh], vehDown, crew.Driver, crew.Gunner);
    }
    if (hasCraft)
    {
        // the air war: the missile site, the Gepards, the flak guns; on its own clock
        AirClock += DeltaTime;
        System.Collections.Generic.Dictionary<int, Vector3> at = new System.Collections.Generic.Dictionary<int, Vector3>();
        foreach ((Entity b, BodyInfo bi) in Body) if (Placed.Has(b)) at[bi.Platoon] = Placed[b].To;
        ImmutableArray<(int, Vector3)>.Builder gepards = ImmutableArray.CreateBuilder<(int, Vector3)>();
        if (c.Mission)
            foreach ((Entity g, UnitType ty) in Unit)
                if (ty == UnitType.Tank && Side[g] == 1 && Strength[g] > 0 && at.TryGetValue(g.Id, out Vector3 gp)) gepards.Add((g.Id, gp));
        // the missile site: its radar mast and launcher on the ground 300 m behind the great gun (or near the far edge)
        Vector2 gunAt = Layout.Gun >= 0 ? HexCenter(Map, hm, Layout.Gun) : new Vector2(cs.Position.X, 340);
        float radarZ = MathF.Max(40, gunAt.Y - 300);
        Vector3 radar = new Vector3(gunAt.X, GroundY(Map, hm, gunAt.X, radarZ) + 15, radarZ);
        bool wasLost = ars.Hp <= 0;
        (Arsenal na, ImmutableArray<Missile> ms, ImmutableSortedDictionary<int, float> spin, ImmutableArray<Flak> flak, ImmutableArray<Vector3> fl) =
            AirWar(Map, c, AirClock, DeltaTime, cs, ars, Missiles, flares.ToImmutable(), AaSpin, gepards.ToImmutable(), FlakShown, radar, (long)(AirClock * 1000));
        ImmutableArray<(int Id, FlakGun G)> flaks = FlakGuns.Select(x => (x.Item1.Id, x.Item2)).ToImmutableArray();
        (ImmutableArray<FlakShell> shells, ImmutableArray<(int Id, FlakGun G)> laid, float hull, bool firing) = FlakStep(Map, c, AirClock, DeltaTime, cs, na.Hp, flaks, FlakShells);
        for (int k = 0; k < laid.Length; k++) if (laid[k].G != flaks[k].G) FlakGuns[new Entity(laid[k].Id)] = laid[k].G;
        if (!shells.SequenceEqual(FlakShells)) FlakShells = shells;
        ars = na with { Hp = MathF.Max(0, hull), Lock = firing && na.Lock == 0 ? 3 : na.Lock };
        if (!ms.SequenceEqual(Missiles)) Missiles = ms;
        if (!spin.SequenceEqual(AaSpin)) AaSpin = spin;
        if (!flak.SequenceEqual(FlakShown)) FlakShown = flak;
        if (!fl.SequenceEqual(Flares)) Flares = fl;
        if (!wasLost && ars.Hp <= 0)
        {
            ars = ars with { LostAt = SimTime };
            // shot down: everyone aboard dies with it
            foreach ((Entity pe, PlayerPose pp) in Pose)
                if (pp.Seat >= 3 && UnitId.Has(pe) && redUnit >= 0)
                {
                    // twice: the first only downs a man (Kill), the second kills him
                    shots.Add(new PlayerShot(++seq, redUnit, pe.Id, -1, 1000, true, SimTime));
                    shots.Add(new PlayerShot(++seq, redUnit, pe.Id, -1, 1000, true, SimTime));
                }
            st = new CraftSeats(-1, -1, -1);
            notes.Add($"t{SimTime:0} The gunship is down. A new one in {c.CraftRespawn:0} s");
        }
        if (ars.Hp <= 0)
        {
            st = new CraftSeats(-1, -1, -1);
            if (SimTime - ars.LostAt >= c.CraftRespawn)
            {
                Vector2 home = CraftHome(Map, hm);
                cs = new CraftState(new Vector3(home.X, CraftGround(Map, hm, new Vector3(home.X, 0, home.Y), 0), home.Y), Vector3.Zero, 0, 0, 0, 0, 0, 0, 0);
                ars = FullArsenal(c);
            }
        }
        else
        {
            // loading and repairs, landed at home
            Vector2 home = CraftHome(Map, hm);
            float agl = cs.Position.Y - CraftGround(Map, hm, cs.Position, cs.Yaw);
            if (agl < 3 && Vector2.Distance(new Vector2(cs.Position.X, cs.Position.Z), home) < c.ResupplyRadius)
            {
                bool Every(float s) => (int)(SimTime / s) != (int)((SimTime - DeltaTime) / s);
                ars = ars with
                {
                    Chin = Math.Min(c.ChinRounds, ars.Chin + (Every(0.1f) ? 20 : 0)),
                    Rockets = Math.Min(c.CraftRockets, ars.Rockets + (Every(2) ? 1 : 0)),
                    Flares = Math.Min(c.Flares, ars.Flares + (Every(4) ? 1 : 0)),
                    Hp = MathF.Min(100, ars.Hp + 4 * DeltaTime),
                };
            }
        }
        if (st.Pilot < 0)
        {
            // nobody flying: it keeps on as it was left, hovering or flying on the same line (climbing or sinking as it was, between 2 m and 400 m
            // over the ground), until it reaches the battlefield's edge, where it stops and hovers; on the ground it stays put
            float ground = CraftGround(Map, hm, cs.Position, cs.Yaw);
            Vector3 far = new Vector3(HexCenter(Map, hm, Map.N - 1).X, 0, HexCenter(Map, hm, Map.N - 1).Y);
            Vector3 v = cs.Position.Y - ground < 0.5f ? Vector3.Zero : cs.Velocity;
            Vector3 p = cs.Position + v * DeltaTime;
            if (p.X < 30 || p.Z < 30 || p.X > far.X - 30 || p.Z > far.Z - 30) { p = cs.Position; v = Vector3.Zero; }
            float g = CraftGround(Map, hm, p, cs.Yaw);
            if (v != Vector3.Zero && (p.Y < g + 2 || p.Y > g + 400)) { p.Y = Math.Clamp(p.Y, g + 2, g + 400); v.Y = 0; }
            cs = cs with { Position = p with { Y = MathF.Max(p.Y, g) }, Velocity = v };
        }
        Craft[craft] = cs;
        Stations[craft] = st;
        NetCraft[craft] = new NetCraftView(cs.Position.X, cs.Position.Y, cs.Position.Z, cs.Velocity.X, cs.Velocity.Y, cs.Velocity.Z, cs.Yaw, cs.Pitch, cs.Roll,
            cs.GunLYaw, cs.GunLPitch, cs.GunRYaw, cs.GunRPitch, st.Pilot, st.GunL, st.GunR, ars.Chin, ars.Rockets, ars.Flares, ars.Hp, ars.Lock, ars.Hp <= 0,
            ars.Hp > 0 && Vector2.Distance(new Vector2(cs.Position.X, cs.Position.Z), CraftHome(Map, hm)) < c.ResupplyRadius && cs.Position.Y - CraftGround(Map, hm, cs.Position, cs.Yaw) < 3,
            st.Chin, cs.ChinYaw, cs.ChinPitch);
        if (Munitions[craft] != ars) Munitions[craft] = ars;
    }
    foreach (int cid in inspect.Keys.ToArray()) if (!Clients.Any(k => k.Id == cid)) inspect.Remove(cid);
    // drags end when the man dragged is up or dead, or his mate is down, gone or too far
    foreach ((Entity pe, int by) in Dragger)
    {
        bool hurt = Combat.Has(pe) && Combat[pe].BleedUntil >= 0 && Combat[pe].DownUntil < 0;
        bool mateOk = byClient.TryGetValue(by, out Entity me) && ids.Contains(by) && Combat.Has(me) && Combat[me].BleedUntil < 0 && Combat[me].DownUntil < 0;
        bool close = mateOk && Pose.Has(pe) && Pose.Has(me) && Pose[me].Seat == 0 && Vector3.Distance(Pose[pe].Position, Pose[me].Position) < 10;
        if (!hurt || !close) Dragger.Remove(pe);
    }
    // spotted enemies fade from the helmets; drawn lines fade from the maps after three minutes
    foreach (int b in spotted.Keys.ToArray()) if (SimTime - spotted[b] > c.SpotSeconds || !(Body.Has(new Entity(b)) || (Drill.Has(new Entity(b)) && Drill[new Entity(b)].DeadAt < 0) || (FlakGuns.Has(new Entity(b)) && FlakGuns[new Entity(b)].Hp > 0))) spotted.Remove(b);
    for (int i = strokes.Count - 1; i >= 0; i--) if (SimTime - strokes[i].T > 180 || !ids.Contains(strokes[i].Client)) strokes.RemoveAt(i);
    ImmutableSortedDictionary<int, float> spNow = spotted.ToImmutable();
    if (!spNow.Keys.SequenceEqual(Spotted.Keys) || !spNow.Values.SequenceEqual(Spotted.Values)) Spotted = spNow;
    if (!strokes.SequenceEqual(Strokes)) Strokes = strokes.ToImmutable();
    if (notes.Count > 0) PlayerNotes = [.. notes.AsEnumerable().Reverse().Concat(PlayerNotes).Take(40)];
    ImmutableSortedDictionary<int, int> insp = inspect.ToImmutable();
    if (!insp.SequenceEqual(Inspecting)) Inspecting = insp;
    // the escort dropship: keeps by the players, fires on what they lase (EscortStep); its hits go to the fire phase as the player's who lased
    {
        ImmutableArray<(int Id, Vector3 P, float Yaw, int Seq, Vector3 To)>.Builder ps = ImmutableArray.CreateBuilder<(int Id, Vector3 P, float Yaw, int Seq, Vector3 To)>();
        foreach ((Entity pe, PlayerPose pp) in Pose)
        {
            if (!NetPlayer.Has(pe) || !Combat.Has(pe) || Combat[pe].DownUntil >= 0) continue;
            LaserMark lm = Laser.Has(pe) ? Laser[pe] : new LaserMark(0, default, default, 0);
            Vector3 at = pp.Seat >= 3 && Craft.Count > 0 ? Craft.First().Value.Position : pp.Position;
            ps.Add((pe.Id, at, pp.Yaw, lm.Seq, lm.To));
        }
        ImmutableArray<(int Body, int Unit, Vector3 P)>.Builder foes = ImmutableArray.CreateBuilder<(int Body, int Unit, Vector3 P)>();
        // the enemy near the spot it fires on, and near where its rounds in flight will strike
        Vector3[] strikes = EscortShots.Where(x => !x.Done).Select(x => x.To).ToArray();
        if (Escort.AimUntil > SimTime || strikes.Length > 0)
            foreach ((Entity b, BodyAt ba) in Placed)
                if (ba.Side == 1 && ba.Alive && Body.Has(b) && Body[b].Hp > 0
                    && ((Escort.AimUntil > SimTime && new Vector2(ba.To.X - Escort.Aim.X, ba.To.Z - Escort.Aim.Z).Length() < 12) || strikes.Any(x => Vector3.Distance(x, ba.To) < 14)))
                    foes.Add((b.Id, Body[b].Platoon, ba.To));
        // and the killhouse's men (unit -2), so it can be tried out there; the UI area's take no harm
        if (Escort.AimUntil > SimTime || strikes.Length > 0)
            foreach ((Entity d, DrillMan dm) in Drill)
                if (dm.Site == "kill" && dm.DeadAt < 0 && dm.Hp > 0
                    && ((Escort.AimUntil > SimTime && new Vector2(dm.Home.X - Escort.Aim.X, dm.Home.Z - Escort.Aim.Z).Length() < 12) || strikes.Any(x => Vector3.Distance(x, dm.Home) < 14)))
                    foes.Add((d.Id, -2, dm.Home));
        // and the flak guns (unit -2 too: their health is their own)
        if (Escort.AimUntil > SimTime || strikes.Length > 0)
            foreach ((Entity g, FlakGun fg) in FlakGuns)
                if (fg.Hp > 0 && ((Escort.AimUntil > SimTime && new Vector2(fg.P.X - Escort.Aim.X, fg.P.Z - Escort.Aim.Z).Length() < 12) || strikes.Any(x => Vector3.Distance(x, fg.P) < 14)))
                    foes.Add((g.Id, -2, fg.P));
        (EscortState es, ImmutableArray<EscortShot> efx, ImmutableArray<(int Unit, int Body, float Damage)> ehits) = EscortStep(Escort, EscortShots, SimTime, DeltaTime, Map, hm, ps.ToImmutable(), foes.ToImmutable(), c.CannonDamage, c.RocketDamage);
        Entity fe = new Entity(es.Follow);
        foreach ((int hu, int hb, float dmg) in ehits)
            if (hu == -2) { Entity de = new Entity(hb); if (FlakGuns.Has(de)) FlakGuns[de] = FlakGuns[de] with { Hp = FlakGuns[de].Hp - dmg }; else if (Drill.Has(de) && Drill[de].DeadAt < 0) Drill[de] = Drill[de] with { Hp = Drill[de].Hp - dmg }; }
            else shots.Add(new PlayerShot(++seq, es.Follow, hu, hb, dmg, true, SimTime, Units.Has(fe) ? Units[fe] : null));
        if (es != Escort) Escort = es;
        if (!efx.SequenceEqual(EscortShots)) EscortShots = efx;
    }
    // the flak guns' bodies, for rounds to hit and clients to draw; a wreck where one was knocked out
    foreach ((Entity g, FlakGun fg) in FlakGuns)
    {
        if (fg.Hp > 0)
        {
            BodyAt stands = new BodyAt(fg.P, fg.P, fg.Yaw, fg.Yaw, true, 0, UnitType.Art, 1, 0, Arms.Rifle, fg.Yaw, 0.4f);
            if (!Placed.Has(g) || Placed[g] != stands) Placed[g] = stands;
        }
        else if (fg.Wreck < 0)
        {
            Entity wreck = Spawn();
            Fallen[wreck] = new FallenAt(fg.P.X, fg.P.Z, fg.Yaw, fg.Yaw, UnitType.Art, 1, Arms.Rifle, SimTime);
            FlakGuns[g] = fg with { Wreck = wreck.Id };
            if (Placed.Has(g)) Placed.Remove(g);
        }
    }
    if (shots.Count != Shots.Length || seq != ShotSeq)
    {
        Shots = shots.ToImmutable();
        ShotSeq = seq;
    }
}
