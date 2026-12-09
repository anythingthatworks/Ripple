// Map generator settings (testbed C.map, scaled to an 80×52 map of 100 m hexes: Config.HexMeters). Scale: how many of
// these hexes make one of the testbed's, so the generator's distances (between towns, around entry roads) keep their
// size on the ground.
record MapCfg
{
    public int W { get; init; } = 80;
    public int H { get; init; } = 52;
    public int Scale { get; init; } = 2;
    public int Entries { get; init; } = 2;
    public float ElevFreq { get; init; } = 0.055f;
    // Relief: metres per elevation level, and the height of the rolling swells laid over the levels (none on water).
    public float LevelMeters { get; init; } = 20;
    public float HillMeters { get; init; } = 45;
    public float PFlat { get; init; } = 0.42f;
    public float PH1 { get; init; } = 0.24f;
    public float PH2 { get; init; } = 0.16f;
    public float PH3 { get; init; } = 0.11f;
    public float ForestFrac { get; init; } = 0.2f;
    public float ForestFreq { get; init; } = 0.11f;
    public int Rivers { get; init; } = 2;
    public float LakeChance { get; init; } = 0.6f;
    public int LakeMin { get; init; } = 16;
    public int LakeMax { get; init; } = 48;
    public int Cities { get; init; } = 5;
    public int Factories { get; init; } = 3;
    public int Oil { get; init; } = 3;
}
