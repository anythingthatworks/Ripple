// The strategy layer of a map (BuildStrategy): its points in three orders (points worth fighting over, positions to shoot at
// them from, positions to attack those from) and the entry roads; the starting front, as pairs of neighbouring hexes (a, b,
// a, b, ...) across the border between the ground nearer blue's supply and the ground nearer red's; and the attacks,
// flowing inward from each position to the one it targets.
record StrategyMap(ImmutableArray<StratNode> Nodes, ImmutableArray<int> Front, ImmutableArray<StratAttack> Attacks);
