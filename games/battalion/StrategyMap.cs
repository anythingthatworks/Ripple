// The grand-strategy layer: the points worth holding and the pathways between them, for ordering battalions (where they
// attack, where they fall back to).
record StrategyMap(ImmutableArray<StratNode> Nodes, ImmutableArray<StratEdge> Edges);
