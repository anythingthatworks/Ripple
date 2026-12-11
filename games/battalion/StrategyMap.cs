// The strategy layer of a map (BuildStrategy): its important points, the pathways between neighbouring points, and the
// starting front, as pairs of neighbouring hexes (a, b, a, b, ...) on either side of the border between the ground nearer
// blue's supply and the ground nearer red's.
record StrategyMap(ImmutableArray<StratNode> Nodes, ImmutableArray<StratEdge> Edges, ImmutableArray<int> Front);
