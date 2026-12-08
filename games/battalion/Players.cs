// Every frame: connected clients become player soldiers at the start (and leave when they disconnect); their positions
// come from their clients; they mount the vehicle (first in drives, the next takes the turret) and dismount; the hits they
// report wait in Shots for the next fire phase; their rangefinder marks go out to every client.
void Players(ImmutableArray<NetClient> Clients)
{
    if (Map.N == 0) return;
    Config c = Settings;
    float hm = c.HexMeters;
    long seq = ShotSeq;
    ImmutableArray<PlayerShot>.Builder shots = Shots.Where(s => s.Seq > ShotsDone).ToImmutableArray().ToBuilder();
    ImmutableSortedDictionary<int, Entity>.Builder byClient = ImmutableSortedDictionary.CreateBuilder<int, Entity>();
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
    ImmutableHashSet<int> ids = Clients.Select(x => x.Id).ToImmutableHashSet();
    foreach ((int cid, Entity e) in byClient)
    {
        if (ids.Contains(cid)) continue;
        Destroy(e);
        if (crew.Driver == cid) crew = crew with { Driver = -1 };
        if (crew.Gunner == cid) crew = crew with { Gunner = -1 };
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
        else if (ci.Position != default) Tile[e] = HexAt(Map, hm, ci.Position.X, ci.Position.Z);
        bool down = Combat.Has(e) && Combat[e].DownUntil >= 0;
        if (down)
        {
            if (crew.Driver == ci.Id) crew = crew with { Driver = -1 };
            if (crew.Gunner == ci.Id) crew = crew with { Gunner = -1 };
        }
        int seat = crew.Driver == ci.Id ? 1 : crew.Gunner == ci.Id ? 2 : 0;
        LaserMark mark = Laser.Has(e) ? Laser[e] : new LaserMark(0, default, default, 0);
        foreach (ClientAction a in ci.Actions)
        {
            switch (a.Kind)
            {
                case "laser":
                    if (down || seat != 0) break;
                    mark = new LaserMark(mark.Seq + 1, a.Point - a.Direction * a.Value, a.Point, a.Value);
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
                    int shooter = cannon && hasVeh ? veh.Id : e.Id;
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
    if (shots.Count != Shots.Length || seq != ShotSeq)
    {
        Shots = shots.ToImmutable();
        ShotSeq = seq;
    }
}
