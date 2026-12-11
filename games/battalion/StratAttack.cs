// The best way for Side to move from point From to its neighbouring point To (BuildStrategy): an "attack" when To starts
// on the other side of the front, else "defend" (moving up to hold it). Path: the hexes from From to To that reach To while
// keeping out of its sight as much as possible (behind ground, in forest, on higher ground). Cost: the effort, exposure
// counted in; Exposed: metres of the way within 2 km of To and in its open sight.
record StratAttack(int From, int To, int Side, string Kind, float Cost, float Exposed, ImmutableArray<int> Path);
