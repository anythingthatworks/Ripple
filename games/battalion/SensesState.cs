// What a unit sees: the hexes in its sight, the enemies it spots now and spotted last tick, whether it saw a friendly that
// sees an enemy, and when it last had contact.
record SensesState
{
    public ImmutableArray<int> Vis { get; init; } = ImmutableArray<int>.Empty;
    public ImmutableArray<int> Spot { get; init; } = ImmutableArray<int>.Empty;
    public ImmutableArray<int> SpotPrev { get; init; } = ImmutableArray<int>.Empty;
    public bool SawSpotter { get; init; }
    public float LastContactT { get; init; } = -1e9f;
}
