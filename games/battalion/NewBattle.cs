// A new map starts a new battle: every unit gone, both sides back to their territory (their battalions deploy on the front line on the first tick: Deploy), and the players'
// vehicle and dropship parked at the start. Players rejoin at the start on the next frame.
void NewBattle(HexMap Map)
{
    foreach ((Entity e, int _) in UnitId) Destroy(e);
    foreach ((Entity e, BodyInfo _) in Body) Destroy(e);
    foreach ((Entity e, FallenAt _) in Fallen) Destroy(e);
    foreach ((Entity e, Dugout _) in Dugouts) Destroy(e);
    int n = Map.N;
    Config c = Settings;
    SimTime = 0;
    Tick = 0;
    Winner = -1;
    WonFor = 0;
    Events = ["New battle on a new battlefield"];
    PlayerNotes = ImmutableArray<string>.Empty;
    Sides = [new SideStats(), new SideStats()];
    Contacts = [ImmutableSortedDictionary<int, Contact>.Empty, ImmutableSortedDictionary<int, Contact>.Empty];
    ImmutableArray<int> zerosI = ImmutableArray.Create(new int[n]);
    ImmutableArray<float> zerosF = ImmutableArray.Create(new float[n]);
    Sight = [zerosI, zerosI];
    Threat = [new ThreatMap(zerosF, zerosF, zerosF, zerosF), new ThreatMap(zerosF, zerosF, zerosF, zerosF)];
    Pins = [ImmutableSortedDictionary<int, float>.Empty, ImmutableSortedDictionary<int, float>.Empty];
    Forest = Map.Forest;
    Scar = zerosF;
    Trench = ImmutableArray.Create(new byte[n]);
    Wreck = ImmutableArray.Create(new byte[n]);
    VegHP = Enumerable.Repeat(1f, n).ToImmutableArray();
    Shattered = ImmutableArray.Create(new bool[n]);
    int[] owner = Enumerable.Repeat(-1, n).ToArray();
    // each side holds its territory, and whole any town whose middle lies in it
    for (int t = 0; t < n; t++) owner[t] = Strategy.Territory[t];
    foreach (Objective o in Map.Objs) if (o.Home < 0) foreach (int t in o.Tiles) owner[t] = Strategy.Territory[o.Center];
    for (int f = 0; f < 2; f++) foreach (int t in Map.Entries[f]) owner[t] = f;
    Owner = [.. owner];
    CapF = Enumerable.Repeat(-1, n).ToImmutableArray();
    CapT = zerosF;
    Shots = ImmutableArray<PlayerShot>.Empty;
    ShotsDone = ShotSeq;
    Gun = new GunState(-100, 30, 0, 100);

    int start = StartTile(Map);
    Vector2 p = HexCenter(Map, c.HexMeters, start);
    Entity v = Spawn();
    if (c.Mission) goto craft; // no IFV in the mission
    UnitId[v] = v.Id;
    Unit[v] = UnitType.Ifv;
    Side[v] = 0;
    Tile[v] = start;
    Strength[v] = 100;
    Supply[v] = c.Types[(int)UnitType.Ifv].MaxSupply;
    Motion[v] = new MotionState();
    Plan[v] = new PlanState { Kind = "player", Node = "PLAYER", Why = "players' vehicle" };
    Mind[v] = new MindState();
    Combat[v] = new CombatState();
    Senses[v] = new SensesState();
    Wounds[v] = new WoundsState();
    Logi[v] = new LogiState();
    Crew[v] = new CrewState(-1, -1);
    Vehicle[v] = new VehicleState(new Vector3(p.X + 12, 0, p.Y), 0, 0, 0);

craft:
    // the dropship, landed on the other side of the start
    foreach ((Entity e, CraftState _) in Craft) Destroy(e);
    Entity k = Spawn();
    Vector2 kp = CraftHome(Map, c.HexMeters);
    Craft[k] = new CraftState(new Vector3(kp.X, CraftGround(Map, c.HexMeters, new Vector3(kp.X, 0, kp.Y), 0), kp.Y), Vector3.Zero, 0, 0, 0, 0, 0, 0, 0);
    Stations[k] = new CraftSeats(-1, -1, -1);
    Munitions[k] = FullArsenal(c);
    Missiles = ImmutableArray<Missile>.Empty;
    Spotted = ImmutableSortedDictionary<int, float>.Empty;
    Strokes = ImmutableArray<Stroke>.Empty;
    Flares = ImmutableArray<Vector3>.Empty;
    FlakShown = ImmutableArray<Flak>.Empty;
    AaSpin = ImmutableSortedDictionary<int, float>.Empty;
    // the flak guns, facing the way the players come
    foreach ((Entity e, FlakGun _) in FlakGuns) Destroy(e);
    FlakShells = ImmutableArray<FlakShell>.Empty;
    if (c.Mission)
    {
        Mission plan = MissionLayout(Map, c.HexMeters);
        foreach (int t in FlakSites(Map, c.HexMeters, plan))
        {
            Entity g = Spawn();
            Vector2 at = HexCenter(Map, c.HexMeters, t);
            FlakGuns[g] = new FlakGun(new Vector3(at.X, GroundY(Map, c.HexMeters, at.X, at.Y), at.Y), plan.Toward, c.FlakHp);
        }
    }
}
