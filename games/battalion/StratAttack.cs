// The way from point From to the point it targets, To (BuildStrategy): an "approach" from a 3rd-order position to its
// 2nd-order one, an "assault" from a 2nd-order position to its 1st-order point. Side: the side From starts on. Path: the
// hexes from From to To that reach To while keeping out of its sight as much as possible (behind ground, in forest, on
// higher ground). Cost: the effort, exposure counted in; Exposed: metres of the way within 2 km of To and in its open sight.
record StratAttack(int From, int To, int Side, string Kind, float Cost, float Exposed, ImmutableArray<int> Path);
