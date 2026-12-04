// The testbed's constants. Unit types are indexed by UnitType: Inf, Tank, Art, Log, Player, Ifv. Speeds are hexes a second:
// halved when hexes went from 100 m to 200 m, so units keep their speed on the ground.
Config DefaultSettings() => new Config
{
    Types =
    [
        new TypeCfg { Cost = 100, Speed = 0.06f, Range = 2, FireCooldown = 2, SoftAttack = 5, HardAttack = 1.6f, MaxSupply = 100, AmmoCost = 2, MoveCost = 0.6f, Upkeep = 0.04f, MaxEntrench = 1, DigRate = 0.04f, EntrenchProtect = 0.8f, MoveFirePenalty = 0.5f, RecoverRate = 0.5f, Bodies = 9, BodySpacing = 7 },
        new TypeCfg { Cost = 200, Speed = 0.15f, Range = 4, FireCooldown = 3, SoftAttack = 5, HardAttack = 7, Hard = true, MaxSupply = 100, AmmoCost = 3, MoveCost = 1.4f, Upkeep = 0.05f, MoveFirePenalty = 0.6f, RecoverRate = 0.4f, Bodies = 4, BodySpacing = 22 },
        new TypeCfg { Cost = 150, Speed = 0.075f, Range = 9, FireCooldown = 6, SoftAttack = 8, HardAttack = 4, MaxSupply = 100, AmmoCost = 5, MoveCost = 0.6f, Upkeep = 0.04f, MoveFirePenalty = 1, RecoverRate = 0.4f, Bodies = 4, BodySpacing = 25,
            MinRange = 2, SetupTime = 8, Splash = 0.4f, UnseenAccuracy = 0.5f, SoundRange = 12, SoundError = 3, UnseenArtMemory = 20, AbandonMemory = 60, AbandonRadius = 2, AbandonPathCost = 8, MaxThreat = 0.3f, SafeSearch = 4 },
        new TypeCfg { Speed = 0.2f, RecoverRate = 0.6f, Bodies = 1 },
        new TypeCfg { Speed = 0.06f, Range = 2, FireCooldown = 2, SoftAttack = 5, HardAttack = 2, MoveFirePenalty = 0.5f, EntrenchProtect = 0.8f, RecoverRate = 0.5f, Bodies = 1 },
        new TypeCfg { Speed = 0.16f, Range = 3, FireCooldown = 2.5f, SoftAttack = 4, HardAttack = 3.5f, Hard = true, MaxSupply = 300, AmmoCost = 2, MoveCost = 0.8f, Upkeep = 0.04f, MoveFirePenalty = 0.6f, RecoverRate = 0.4f, Bodies = 1 },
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
