// The whole battle while a phase works on it (the testbed's S and M). Phases are helpers that change it in place; the
// reaction that ran the phase writes the parts it may change back to the variables.
record World
{
    public HexMap M { get; init; }
    public Config C { get; init; }
    public float T { get; set; }
    public UnitState[] U { get; set; }
    public int[] Ix { get; set; }
    public FacW[] F { get; init; }
    public bool[] Forest { get; init; }
    public float[] Scar { get; init; }
    public byte[] Trench { get; init; }
    public byte[] Wreck { get; init; }
    public float[] VegHP { get; init; }
    public bool[] Shattered { get; init; }
    public int[] Owner { get; init; }
    public int[] CapF { get; init; }
    public float[] CapT { get; init; }
    public int[] Occ { get; init; }
    public byte[] OccMask { get; init; }
    public byte[] OccMaskL { get; init; }
    public ImmutableArray<int> Territory { get; init; } // StrategyMap.Territory
    public int Winner { get; set; }
    // The dead players wait (no respawn): their gunship is lost and its replacement has not come yet.
    public bool HoldDead { get; init; }
    public ImmutableArray<FxRec>.Builder Fx { get; init; }
    public ImmutableArray<string>.Builder Log { get; init; }
    public ImmutableArray<SpawnReq>.Builder Spawns { get; init; }
}
