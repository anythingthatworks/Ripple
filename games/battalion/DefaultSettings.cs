// The testbed's constants. Unit types are indexed by UnitType: Inf, Tank, Art, Log, Player, Ifv. Speeds are hexes a second:
// doubled when hexes went from 200 m to 100 m, and again to 50 m, so units keep their speed on the ground. Squads: how many squads (each a unit in its own hex) a battalion fields.
Config DefaultSettings() => new Config
{
    Types =
    [
        new TypeCfg { Speed = 0.24f, Range = 8, FireCooldown = 1, Burst = 5, SoftAttack = 5, HardAttack = 3.5f, MaxSupply = 100, AmmoCost = 0.25f, MoveCost = 0.6f, Upkeep = 0.04f, MaxEntrench = 1, DigRate = 0.04f, EntrenchProtect = 0.8f, MoveFirePenalty = 0.5f, RecoverRate = 0.5f, Bodies = 9, BodySpacing = 7, Squads = 4 },
        new TypeCfg { Speed = 0.6f, Range = 16, FireCooldown = 1.2f, Burst = 6, SoftAttack = 5, HardAttack = 7, Hard = true, MaxSupply = 100, AmmoCost = 0.3f, MoveCost = 1.4f, Upkeep = 0.05f, MoveFirePenalty = 0.6f, RecoverRate = 0.4f, Bodies = 1, BodySpacing = 22, Squads = 4 },
        new TypeCfg { Speed = 0.3f, Range = 36, FireCooldown = 2.4f, Burst = 4, SoftAttack = 3.2f, HardAttack = 1.6f, MaxSupply = 100, AmmoCost = 0.5f, MoveCost = 0.6f, Upkeep = 0.04f, MoveFirePenalty = 1, RecoverRate = 0.4f, Bodies = 2, BodySpacing = 25, Squads = 2,
            MinRange = 8, SetupTime = 8, Splash = 0.4f, UnseenAccuracy = 0.5f, SoundRange = 48, SoundError = 12, UnseenArtMemory = 20, AbandonMemory = 60, AbandonRadius = 8, AbandonPathCost = 8, MaxThreat = 0.3f, SafeSearch = 16 },
        new TypeCfg { Speed = 0.8f, RecoverRate = 0.6f, Bodies = 1 },
        new TypeCfg { Speed = 0.24f, Range = 8, FireCooldown = 2, SoftAttack = 5, HardAttack = 2, MoveFirePenalty = 0.5f, EntrenchProtect = 0.8f, RecoverRate = 0.5f, Bodies = 1 },
        new TypeCfg { Speed = 0.64f, Range = 12, FireCooldown = 2.5f, SoftAttack = 4, HardAttack = 3.5f, Hard = true, MaxSupply = 300, AmmoCost = 0.5f, MoveCost = 0.8f, Upkeep = 0.04f, MoveFirePenalty = 0.6f, RecoverRate = 0.4f, Bodies = 1 },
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
