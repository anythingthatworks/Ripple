// The strategy layer of a map (BuildStrategy): its important points, the pathways between neighbouring points, the
// starting front, as pairs of neighbouring hexes (a, b, a, b, ...) on either side of the border between the ground nearer
// blue's supply and the ground nearer red's, and the best approach for each attack across the front.
record StrategyMap(ImmutableArray<StratNode> Nodes, ImmutableArray<StratEdge> Edges, ImmutableArray<int> Front, ImmutableArray<StratAttack> Attacks);
