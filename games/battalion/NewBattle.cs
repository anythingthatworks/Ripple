// A new map starts a new battle: every unit gone, both sides back to their starting economy and entry roads, and the players'
// vehicle parked at the start. Players rejoin at the start on the next frame.
void NewBattle(HexMap Map)
{
    foreach (var (e, _) in UnitId) Destroy(e);
    foreach (var (e, _) in Body) Destroy(e);
    var n = Map.N;
    var c = Settings;
    SimTime = 0;
    Tick = 0;
    Winner = -1;
    WonFor = 0;
    Events = ["New battle on a new battlefield"];
    Economy = [new Econ { Supply = c.StartSupply, Prod = c.StartProd }, new Econ { Supply = c.StartSupply, Prod = c.StartProd }];
    Contacts = [ImmutableSortedDictionary<int, Contact>.Empty, ImmutableSortedDictionary<int, Contact>.Empty];
    var zerosI = ImmutableArray.Create(new int[n]);
    var zerosF = ImmutableArray.Create(new float[n]);
    Sight = [zerosI, zerosI];
    Threat = [new ThreatMap(zerosF, zerosF, zerosF, zerosF), new ThreatMap(zerosF, zerosF, zerosF, zerosF)];
    Pins = [ImmutableSortedDictionary<int, float>.Empty, ImmutableSortedDictionary<int, float>.Empty];
    Forest = Map.Forest;
    Scar = zerosF;
    Trench = ImmutableArray.Create(new byte[n]);
    Wreck = ImmutableArray.Create(new byte[n]);
    VegHP = Enumerable.Repeat(1f, n).ToImmutableArray();
    Shattered = ImmutableArray.Create(new bool[n]);
    var owner = Enumerable.Repeat(-1, n).ToArray();
    for (var f = 0; f < 2; f++) foreach (var t in Map.Entries[f]) owner[t] = f;
    Owner = [.. owner];
    CapF = Enumerable.Repeat(-1, n).ToImmutableArray();
    CapT = zerosF;
    Shots = ImmutableArray<PlayerShot>.Empty;
    ShotsDone = ShotSeq;
    NetFx = ImmutableArray<RoundFx>.Empty;

    var start = StartTile(Map);
    var p = HexCenter(Map, c.HexMeters, start);
    var v = Spawn();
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
}
