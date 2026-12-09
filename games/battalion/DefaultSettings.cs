// The testbed's constants. Unit types are indexed by UnitType: Inf, Tank, Art, Log, Player, Ifv. Speeds are hexes a second:
// doubled when hexes went from 200 m to 100 m, so units keep their speed on the ground. Squads: how many squads (each a unit in its own hex) a battalion fields.
Config DefaultSettings() => new Config
{
    Types =
    [
        new TypeCfg { Cost = 300, Speed = 0.12f, Range = 4, FireCooldown = 2, SoftAttack = 5, HardAttack = 3.5f, MaxSupply = 100, AmmoCost = 2, MoveCost = 0.6f, Upkeep = 0.04f, MaxEntrench = 1, DigRate = 0.04f, EntrenchProtect = 0.8f, MoveFirePenalty = 0.5f, RecoverRate = 0.5f, Bodies = 9, BodySpacing = 7, Squads = 4 },
        new TypeCfg { Cost = 200, Speed = 0.3f, Range = 8, FireCooldown = 3, SoftAttack = 5, HardAttack = 7, Hard = true, MaxSupply = 100, AmmoCost = 3, MoveCost = 1.4f, Upkeep = 0.05f, MoveFirePenalty = 0.6f, RecoverRate = 0.4f, Bodies = 1, BodySpacing = 22, Squads = 4 },
        new TypeCfg { Cost = 150, Speed = 0.15f, Range = 18, FireCooldown = 6, SoftAttack = 8, HardAttack = 4, MaxSupply = 100, AmmoCost = 5, MoveCost = 0.6f, Upkeep = 0.04f, MoveFirePenalty = 1, RecoverRate = 0.4f, Bodies = 2, BodySpacing = 25, Squads = 2,
            MinRange = 4, SetupTime = 8, Splash = 0.4f, UnseenAccuracy = 0.5f, SoundRange = 24, SoundError = 6, UnseenArtMemory = 20, AbandonMemory = 60, AbandonRadius = 4, AbandonPathCost = 8, MaxThreat = 0.3f, SafeSearch = 8 },
        new TypeCfg { Speed = 0.4f, RecoverRate = 0.6f, Bodies = 1 },
        new TypeCfg { Speed = 0.12f, Range = 4, FireCooldown = 2, SoftAttack = 5, HardAttack = 2, MoveFirePenalty = 0.5f, EntrenchProtect = 0.8f, RecoverRate = 0.5f, Bodies = 1 },
        new TypeCfg { Speed = 0.32f, Range = 6, FireCooldown = 2.5f, SoftAttack = 4, HardAttack = 3.5f, Hard = true, MaxSupply = 300, AmmoCost = 2, MoveCost = 0.8f, Upkeep = 0.04f, MoveFirePenalty = 0.6f, RecoverRate = 0.4f, Bodies = 1 },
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
