// Every number the simulation uses (the testbed's C), grouped as there. Types and Weights are indexed by UnitType.
record Config
{
    // sim
    public float TickDt { get; init; } = 0.5f;
    public float MinTriggerGap { get; init; } = 0;
    public float Pace { get; init; } = 0.35f;
    public int Vision { get; init; } = 40;
    public float RepathInterval { get; init; } = 4;
    public float BlockRepath { get; init; } = 3;
    public float NoSupplySpeed { get; init; } = 0.5f;
    public float HexMeters { get; init; } = 50;
    // While true, lead squads do not decide for themselves: a battalion marches to its post and stays there until it is gone (assaulters
    // storm on, AssaultPhase), its other squads fight around the lead squad (SupportPhase), and only trucks answer triggers.
    public bool SquadsHold { get; init; } = true;
    // While true, the AI's rounds fly and land but hurt nothing (no damage, suppression, craters or burnt forest), and trucks
    // fear nothing. Players' own shots still hurt.
    public bool NoDamage { get; init; } = false;
    // The playtest's mission (Mission): no war between two sides, only Red's defences around the great gun, which fires every GunEvery seconds, and the players.
    public bool Mission { get; init; } = true;
    public float GunEvery { get; init; } = 75;
    // The gunship: chin gun rounds, rockets, flares; what a rocket does to what it hits (and to soldiers within RocketSplash m: the client says who); its
    // resupply (landed within ResupplyRadius m of where it starts), and how long a lost one takes to be replaced.
    public int ChinRounds { get; init; } = 900;
    public int CraftRockets { get; init; } = 16;
    public int Flares { get; init; } = 6;
    public float RocketDamage { get; init; } = 120;
    public float ResupplyRadius { get; init; } = 120;
    public float CraftRespawn { get; init; } = 20;
    // Air defence (AirWar): the missile site's ceiling (m above the ground), how long it tracks before it fires, its missiles; the Gepards.
    public float Ceiling { get; init; } = 150;
    public float LockTime { get; init; } = 20;
    public float MissileSpeed { get; init; } = 280;
    public float MissileTurn { get; init; } = 0.9f;
    public float MissileDamage { get; init; } = 55;
    public float AaRange { get; init; } = 2200;
    public float AaSpinUp { get; init; } = 2;
    public float AaDamage { get; init; } = 0.35f;
    // The flak guns (FlakStep): how far they reach (m), how long they take to lay on the gunship, how often they fire (s), their shells' speed and what a burst
    // costs its hull (of 100); what it takes to knock one out (a cannon round CannonDamage, a rocket RocketDamage; rifles do nothing).
    public float FlakRange { get; init; } = 700;
    public float FlakLay { get; init; } = 1.2f;
    public float FlakEvery { get; init; } = 1.1f;
    public float FlakSpeed { get; init; } = 450;
    public float FlakDamage { get; init; } = 8;
    public float FlakHp { get; init; } = 150;
    // A sniper's round (a soldier has 100).
    public float SniperDamage { get; init; } = 200;
    // A battalion comes to each side this often (Reinforce), in battle seconds.
    public float ReinforceSeconds { get; init; } = 60;
    // No battalion comes to a side that has this many.
    public int MaxBattalions { get; init; } = 20;
    // How far (hexes) a battalion's other squads look around the lead squad for a place to fight from: infantry, and tanks.
    public int SupportInf { get; init; } = 3;
    public int SupportTank { get; init; } = 4;
    // threat
    public float ThScale { get; init; } = 2.5f;
    public int ThApproach { get; init; } = 12;
    public float ThApproachW { get; init; } = 0.4f;
    public float ThArtW { get; init; } = 0.08f; // its danger is spread over all it can reach
    public float ThHeardW { get; init; } = 0.5f;
    public float ThPrior { get; init; } = 0.8f;
    public int ThPriorScale { get; init; } = 56;
    public int ThFriendRadius { get; init; } = 12;
    public float ThFriendW { get; init; } = 0.35f;
    public float ThRoadFriendly { get; init; } = 0.75f;
    public float ThRoadEnemy { get; init; } = 1.35f;
    public float ThRetreatCost { get; init; } = 6;
    // terrain
    public float EyeHeight { get; init; } = 0.5f;
    public int HeightRangeBonus { get; init; } = 4;
    public int MaxStep { get; init; } = 1;
    public int ConcealSpotRange { get; init; } = 8;
    public int ConcealElev { get; init; } = 1;
    public float CostFlat { get; init; } = 1;
    public float CostPerUphill { get; init; } = 0.6f;
    public float CostForestFoot { get; init; } = 1.5f;
    public float CostForestVeh { get; init; } = 2.6f;
    public float CostRiverFoot { get; init; } = 4;
    public float CostCity { get; init; } = 1.15f;
    public float CoverForestDirect { get; init; } = 0.6f;
    public float CoverForestIndirect { get; init; } = 0.15f;
    public float CoverCityDirect { get; init; } = 0.9f;
    public float CoverCityIndirect { get; init; } = 0.6f;
    public float CoverBase { get; init; } = 1;
    public float CoverRiver { get; init; } = -0.3f;
    public float EntrenchVsArtMult { get; init; } = 1.5f;
    public float DigDelay { get; init; } = 2;
    public float DigSuppMax { get; init; } = 0.35f;
    public float SuppPerDmg { get; init; } = 0.012f; // on top of SuppNear and the shock of bursts (LandImpacts)
    public float SuppArtMult { get; init; } = 1;
    public float SuppDecay { get; init; } = 0.08f;
    // What a round that goes within 3 m of a squad, or strikes its parapet, adds to its suppression (1: pinned).
    public float SuppNear { get; init; } = 0.018f;
    // supply (unlimited at entry roads) and capture
    public float DepotRate { get; init; } = 6;
    public float CaptureTime { get; init; } = 20;
    public float BaseCaptureTime { get; init; } = 60;
    // knowledge & power
    public float Memory { get; init; } = 60;
    public float DangerMemory { get; init; } = 30;
    public float GhostGrace { get; init; } = 6;
    public float PowInf { get; init; } = 1;
    public float PowTank { get; init; } = 2;
    public float PowArt { get; init; } = 1.2f;
    public int Spread { get; init; } = 8;
    // AI v2/v3 facts
    public float HurtBelow { get; init; } = 0.33f;
    public float HurtUntil { get; init; } = 0.85f;
    public float DryBelow { get; init; } = 0.25f;
    public float DryUntil { get; init; } = 0.75f;
    public int OddsRadius { get; init; } = 16;
    public float Contact { get; init; } = 20;
    public int Search { get; init; } = 12;
    public float UnseenFire { get; init; } = 4;
    public float V2AttackOdds { get; init; } = 1.6f;
    // objective choice (goal2)
    public float ValCity { get; init; } = 3;
    public float ValFactory { get; init; } = 4;
    public float ValOil { get; init; } = 3;
    public float ValEntry { get; init; } = 6;
    public float DistScale { get; init; } = 60;
    public float ResScale { get; init; } = 4;
    public float Crowd { get; init; } = 0.35f;
    public float Stick { get; init; } = 1.4f;
    // AI v3
    public float AttackOdds { get; init; } = 1.3f;
    public float PinnedOdds { get; init; } = 0.9f;
    public float PinWindow { get; init; } = 12;
    public float BreakOdds { get; init; } = 0.5f;
    public int HuntScan { get; init; } = 32;
    public float LogBonus { get; init; } = 3;
    public float WeakBonus { get; init; } = 2;
    public float IsoBonus { get; init; } = 1.5f;
    public float FocusBonus { get; init; } = 3;
    public int ScootAfter { get; init; } = 7;
    // battle damage
    public float ScarArt { get; init; } = 1.2f;
    public float ScarArtSplash { get; init; } = 0.4f;
    public float ScarHit { get; init; } = 0.25f;
    public float ScarDeath { get; init; } = 4;
    public float Stage1 { get; init; } = 2;
    public float Stage2 { get; init; } = 6;
    public float Stage3 { get; init; } = 14;
    public float ArtVeg { get; init; } = 0.05f;
    public float HitVeg { get; init; } = 0.02f;
    public float CraterCover { get; init; } = 0.2f;
    public float CraterVehCost { get; init; } = 1.3f;
    public float TrenchHead { get; init; } = 0.5f;
    // logistics
    public float LogCapacity { get; init; } = 400; // two trucks: a platoon of four squads, empty to full
    public float LogTransferRate { get; init; } = 8;
    public float LogLoadRate { get; init; } = 60;
    public float LogOffroadMult { get; init; } = 1.6f;
    // A truck backs off from known enemies this near (hexes); one bringing supply to a squad only from those within LogDeliverFlee.
    public int LogFleeRadius { get; init; } = 10;
    public int LogDeliverFlee { get; init; } = 3;
    public float LogReloadFrac { get; init; } = 0.1f; // under this it goes back to load
    public float LogDeliverBelow { get; init; } = 0.9f;
    public int LogWaitDist { get; init; } = 12;
    public float LogMaxThreat { get; init; } = 0.35f;
    public float LogEscapePenalty { get; init; } = 6;
    // riding (RidePhase), hexes: only to go further than RideMin, and only trucks within RideCall come to pick a platoon up
    public int RideMin { get; init; } = 8;
    public int RideCall { get; init; } = 30;
    // fire (DirectFire): the share of a full load of ammunition (100) that each shot takes. A rifleman carries 210 rounds and a machine gunner 800: four
    // seconds of heavy fire take 3 of each rifleman's and 10 of each gunner's; the launcher has a dozen rockets between the squad; a tank has 42 shells, and plenty for its machine gun.
    public float HeavyCost { get; init; } = 1.4f;
    public float SteadyCost { get; init; } = 0.55f;
    public float RocketCost { get; init; } = 8;
    public float RocketSoft { get; init; } = 10; // hexes: how near men and trucks must be for a rocket
    public float RocketKeep { get; init; } = 40; // supply: below this the rockets left are for armour
    public float ShellCost { get; init; } = 2.4f;
    public float CoaxCost { get; init; } = 0.1f;
    public int DangerClose { get; init; } = 4; // hexes: no shells this near its own side
    public float FallenSeconds { get; init; } = 600; // how long the dead and the wrecks lie
    // assaults and falling back (AssaultPhase, HoldsForBound, FallBackPhase)
    public float DefenderWorth { get; init; } = 1.5f;
    public float StormOdds { get; init; } = 1.5f;
    public float StormWait { get; init; } = 40; // battle time
    public float BoundSeconds { get; init; } = 12;
    public int RushHexes { get; init; } = 2;
    public float BreakAssault { get; init; } = 0.5f;
    public float BreakHold { get; init; } = 0.3f;
    public int ArtSafe { get; init; } = 16;
    // players
    public float RespawnSeconds { get; init; } = 1;
    // Downed (the mission): how long a player bleeds before he dies, the strength he has left meanwhile (a hit takes it), and what a medic's
    // revive gives back; how near a medic (or someone dragging) must be; how long an enemy stays spotted for everyone.
    public float BleedSeconds { get; init; } = 60;
    public float DownedHp { get; init; } = 35;
    public float ReviveHp { get; init; } = 60;
    public float ReviveRange { get; init; } = 3.5f;
    public float DragRange { get; init; } = 4;
    public float SpotSeconds { get; init; } = 10;
    // For testing: a client may down itself (the "cheatdown" action; the "hurt" bot does).
    public bool Cheats { get; init; } = false;
    public float RifleDamage { get; init; } = 60;
    public float CannonDamage { get; init; } = 60;

    public ImmutableArray<TypeCfg> Types { get; init; } = ImmutableArray<TypeCfg>.Empty;
    public ImmutableArray<HexWeights> Weights { get; init; } = ImmutableArray<HexWeights>.Empty;
}
