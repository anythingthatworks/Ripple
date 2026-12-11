// The best way for Side to attack point To from point From (BuildStrategy): the hexes from From to To that reach To while
// keeping out of its sight as much as possible (behind ground, in forest, on higher ground). Cost: the effort, exposure
// counted in; Exposed: metres of the way within 2 km of To and in its open sight.
record StratAttack(int From, int To, int Side, float Cost, float Exposed, ImmutableArray<int> Path);
