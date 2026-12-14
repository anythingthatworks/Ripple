// What has been done to a unit: last hit and by whom, hits from unseen artillery, its last relocation and the area it fled,
// the recent hits, and its kills.
record WoundsState
{
    public float LastHitT { get; init; } = -99;
    public int LastHitBy { get; init; }
    public float LastUnseenArtT { get; init; } = -99;
    public float LastRelocateT { get; init; } = -99;
    public int AbandonTile { get; init; } = -1;
    public float AbandonT { get; init; } = -1e9f;
    public ImmutableArray<HitRec> Hits { get; init; } = ImmutableArray<HitRec>.Empty;
    public int Kills { get; init; }
    // The strength it can heal back to: the share of its bodies still alive (0..100). The dead do not come back.
    public float Fit { get; init; } = 100;
}
