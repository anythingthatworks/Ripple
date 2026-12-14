// One unit type's constants (testbed C.inf / C.tank / C.art / C.log / C.pinf / C.ifv). Bodies: soldiers, tanks or guns it fields.
record TypeCfg
{
    public float Speed { get; init; }
    public float Range { get; init; }
    public float FireCooldown { get; init; }
    public int Burst { get; init; } = 1; // rounds a body fires each time (LaunchRounds)
    public float SoftAttack { get; init; }
    public float HardAttack { get; init; }
    public bool Hard { get; init; }
    public float MaxSupply { get; init; }
    public float AmmoCost { get; init; }
    public float MoveCost { get; init; }
    public float Upkeep { get; init; }
    public float MaxEntrench { get; init; }
    public float DigRate { get; init; }
    public float EntrenchProtect { get; init; }
    public float MoveFirePenalty { get; init; } = 1;
    public float RecoverRate { get; init; }
    public float UnengagedWindow { get; init; } = 8;
    public int Bodies { get; init; } = 1;
    public float BodySpacing { get; init; } = 10;
    public int Squads { get; init; } = 1;
    // artillery
    public float MinRange { get; init; }
    public float SetupTime { get; init; }
    public float Splash { get; init; }
    public float UnseenAccuracy { get; init; } = 1;
    public float SoundRange { get; init; }
    public int SoundError { get; init; }
    public float UnseenArtMemory { get; init; }
    public float AbandonMemory { get; init; }
    public int AbandonRadius { get; init; }
    public float AbandonPathCost { get; init; }
    public float MaxThreat { get; init; }
    public int SafeSearch { get; init; }
}
