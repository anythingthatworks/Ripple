// The strategy layer of a map (BuildStrategy): its points: the points worth fighting over (tier 1), the positions to shoot
// at them from and to assault them from (tier 2), and the entry roads (tier 0), the 1st-order points with their supply
// lines; and the territory: for each hex, the side whose supply a truck reaches more easily (-1: neither).
record StrategyMap(ImmutableArray<StratNode> Nodes, ImmutableArray<int> Territory);
