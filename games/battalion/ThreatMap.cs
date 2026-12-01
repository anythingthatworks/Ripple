// A side's threat map (likelihood 0..1 of being killed at each hex), the logistics version that leaves raiders out, and the
// friendly and enemy influence fields it was built from.
record ThreatMap(ImmutableArray<float> Th, ImmutableArray<float> Log, ImmutableArray<float> Fr, ImmutableArray<float> En);
