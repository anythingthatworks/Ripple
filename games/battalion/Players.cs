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
        bool down = Combat.Has(e) && Combat[e].DownUntil >= 0;
        if (down)
        {
            if (crew.Driver == ci.Id) crew = crew with { Driver = -1 };
            if (crew.Gunner == ci.Id) crew = crew with { Gunner = -1 };
            st = Vacate(st, ci.Id);
        }
        int seat = crew.Driver == ci.Id ? 1 : crew.Gunner == ci.Id ? 2 : st.Pilot == ci.Id ? 3 : st.GunL == ci.Id ? 4 : st.GunR == ci.Id ? 5 : 0;
        if (seat == 0 && hasCraft && !down && Pose.Has(e) && Pose[e].Seat >= 6) seat = Pose[e].Seat; // still aboard, standing or seated
        int before = seat; // what the client's state below was reported from (a seat taken this frame reports from the next)
        LaserMark mark = Laser.Has(e) ? Laser[e] : new LaserMark(0, default, default, 0);
        foreach (ClientAction a in ci.Actions)
        {
            switch (a.Kind)
            {
                case "inspect":
                    if (a.Target < 0) inspect.Remove(ci.Id); else inspect[ci.Id] = (int)a.Target;
                    break;
                case "laser":
                    if (down || (seat != 0 && seat != 6)) break;
                    mark =new LaserMark(mark.Seq + 1, a.Point - a.Direction * a.Value, a.Point, a.Value);
                    Laser[e] = mark;
                    break;
                case "mount":
                    if (!hasVeh || vehDown || down || seat != 0) break;
                    if (crew.Driver < 0) { crew = crew with { Driver = ci.Id }; seat = 1; }
                    else if (crew.Gunner < 0) { crew = crew with { Gunner = ci.Id }; seat = 2; }
                    break;
                case "dismount":
                    if (seat == 1) crew = crew with { Driver = -1 };
                    if (seat == 2) crew = crew with { Gunner = -1 };
                    if (seat <= 2) seat = 0;
                    break;
                case "board":
                    if (!hasCraft || down || seat != 0) break;
                    seat = 6;
                    break;
                case "seat":
                {
                    // aboard: take the cockpit (3), a door gun (4, 5), a bench (7), or stand up (6), if that station is free
                    if (!hasCraft || down || seat < 3) break;
                    int want = (int)a.Value;
                    bool free = want switch { 3 => st.Pilot < 0, 4 => st.GunL < 0, 5 => st.GunR < 0, 6 or 7 => true, _ => false };
                    if (!free) break;
                    st = Vacate(st, ci.Id);
                    st = want switch { 3 => st with { Pilot = ci.Id }, 4 => st with { GunL = ci.Id }, 5 => st with { GunR = ci.Id }, _ => st };
                    seat = want;
                    break;
                }
                case "leave":
                    // out of a door
                    if (seat < 3) break;
                    st = Vacate(st, ci.Id);
                    seat = 0;
                    break;
                case "hit":
                case "cannon":
                {
                    if (down) break;
                    Entity te = new Entity((int)a.Target);
                    int unit = -1, body = -1;
                    if (Body.Has(te)) { unit = Body[te].Platoon; body = te.Id; }
                    else if (UnitId.Has(te)) unit = te.Id;
                    if (unit < 0) break;
                    bool cannon = a.Kind == "cannon";
                    int shooter = cannon && seat == 2 && hasVeh ? veh.Id : e.Id;
                    shots.Add(new PlayerShot(++seq, shooter, unit, body, cannon ? c.CannonDamage : c.RifleDamage, cannon, SimTime));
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
        Pose[e] = new PlayerPose(ci.Position, ci.Yaw, ci.Pitch, seat);
        float health = Strength.Has(e) ? Strength[e] : 100;
        NetPlayer[e] = new NetPlayerView(ci.Id, ci.Name, ci.Position.X, ci.Position.Y, ci.Position.Z, ci.Yaw, ci.Pitch, health, down, seat, hasVeh ? veh.Id : -1, mark);
    }
    if (hasVeh)
    {
        Crew[veh] = crew;
        Vehicle[veh] = vs;
        NetVehicle[veh] = new NetVehicleView(vs.Position.X, vs.Position.Y, vs.Position.Z, vs.Yaw, vs.TurretYaw, vs.TurretPitch, Strength[veh], vehDown, crew.Driver, crew.Gunner);
    }
    if (hasCraft)
    {
        if (st.Pilot < 0)
        {
            // nobody flying: it levels out and lets itself down gently where it is
            float ground = CraftGround(Map, hm, cs.Position, cs.Yaw);
            float y = MathF.Max(ground, cs.Position.Y - 6 * DeltaTime);
            cs = cs with { Position = cs.Position with { Y = y }, Velocity = new Vector3(0, y > ground ? -6 : 0, 0), Pitch = cs.Pitch * 0.9f, Roll = cs.Roll * 0.9f };
        }
        Craft[craft] = cs;
        Stations[craft] = st;
        NetCraft[craft] = new NetCraftView(cs.Position.X, cs.Position.Y, cs.Position.Z, cs.Velocity.X, cs.Velocity.Y, cs.Velocity.Z, cs.Yaw, cs.Pitch, cs.Roll,
            cs.GunLYaw, cs.GunLPitch, cs.GunRYaw, cs.GunRPitch, st.Pilot, st.GunL, st.GunR);
    }
    foreach (int cid in inspect.Keys.ToArray()) if (!Clients.Any(k => k.Id == cid)) inspect.Remove(cid);
    ImmutableSortedDictionary<int, int> insp = inspect.ToImmutable();
    if (!insp.SequenceEqual(Inspecting)) Inspecting = insp;
    if (shots.Count != Shots.Length || seq != ShotSeq)
    {
        Shots = shots.ToImmutable();
        ShotSeq = seq;
    }
}
