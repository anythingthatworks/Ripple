// Everything but the units, in one value for the phases.
record BattleState(float T, ImmutableArray<SideStats> Sides, ImmutableArray<ImmutableSortedDictionary<int, Contact>> Contacts,
    ImmutableArray<ImmutableArray<int>> Sight, ImmutableArray<ThreatMap> Threat, ImmutableArray<ImmutableSortedDictionary<int, float>> Pins,
    ImmutableArray<bool> Forest, ImmutableArray<float> Scar, ImmutableArray<byte> Trench, ImmutableArray<byte> Wreck, ImmutableArray<float> VegHP,
    ImmutableArray<bool> Shattered, ImmutableArray<int> Owner, ImmutableArray<int> CapF, ImmutableArray<float> CapT, int Winner, ImmutableArray<int> Territory);
