// The numbers of the unit types, indexed by UnitType, benchmarked against today's US Army (games/playtest/benchmarks.md). Speeds are hexes a second of battle time: × HexMeters × Pace (17.5) is metres a
// second. Squads: how many squads (each a unit in its own hex) a platoon fields.
//  Infantry: a squad of 9 with M4s, two M249s and a launcher (84 mm), good to 500 m; it marches at 8 km/h, rushes at 15.
//  Tank: M1A2, 42 shells, good to 1,800 m; 40 km/h across country, 66 by road. Artillery: M109A7, 39 shells a gun, 4 shells in the first minute of a mission and 2 a minute overall, reaching 5 km (the
//  battlefield is 8); 25 and 60 km/h. Supply: two 5-ton trucks to a platoon, 31 and 72 km/h.
Config DefaultSettings() => new Config
{
    Types =
    [
        new TypeCfg { Speed = 0.126f, Road = 0.85f, Range = 10, Rounds = 3070, MaxSupply = 100, AmmoCost = 0.55f, MoveCost = 0.1f, Upkeep = 0.02f, MaxEntrench = 1, DigRate = 0.01f, EntrenchProtect = 0.8f, RecoverRate = 0.5f, Bodies = 9, BodySpacing = 7, Squads = 4 },
        new TypeCfg { Speed = 0.63f, Road = 0.6f, Range = 36, Rounds = 42, Hard = true, MaxSupply = 100, AmmoCost = 0.1f, MoveCost = 0.2f, Upkeep = 0.03f, RecoverRate = 0.4f, Bodies = 1, BodySpacing = 22, Squads = 4 },
        new TypeCfg { Speed = 0.4f, Road = 0.42f, Range = 100, FireCooldown = 42, Burst = 4, Rounds = 78, SoftAttack = 3.2f, HardAttack = 1.6f, MaxSupply = 100, AmmoCost = 10.25f, MoveCost = 0.1f, Upkeep = 0.02f, RecoverRate = 0.4f, Bodies = 2, BodySpacing = 25, Squads = 2,
            MinRange = 16, SetupTime = 8, Splash = 0.4f, UnseenAccuracy = 0.5f, SoundRange = 100, SoundError = 12, UnseenArtMemory = 20, AbandonMemory = 60, AbandonRadius = 8, AbandonPathCost = 8, MaxThreat = 0.3f, SafeSearch = 16 },
        new TypeCfg { Speed = 0.8f, Road = 0.7f, RecoverRate = 0.6f, Bodies = 2, BodySpacing = 11 },
        new TypeCfg { Speed = 0.24f, Range = 8, EntrenchProtect = 0.8f, RecoverRate = 0.5f, Bodies = 1 },
        new TypeCfg { Speed = 0.64f, Road = 0.6f, Range = 12, Hard = true, MaxSupply = 300, AmmoCost = 0.5f, MoveCost = 0.8f, Upkeep = 0.04f, RecoverRate = 0.4f, Bodies = 1 },
    ],
    Weights =
    [
        new HexWeights(3, 0.5f, 1, 1, 8, 0.5f, 1),
        new HexWeights(1, 0.5f, 2, 0.5f, 10, 0.3f, 0.5f),
        new HexWeights(1, 0, 1, 0.5f, 10, 0.3f, 1.5f),
        new HexWeights(0, 0, 0, 0, 10, 0.3f, 0),
        new HexWeights(3, 0.5f, 1, 1, 8, 0.5f, 1),
        new HexWeights(1, 0.5f, 2, 0.5f, 10, 0.3f, 0.5f),
    ],
};
