// A pathway between two strategy points: the cheapest way across the ground from A to B (Path: the hexes from A's centre to
// B's), Meters long; Cost: the same in effort (metres, roads cheaper, forest and climbs dearer). Kind: road (mostly on
// roads), forest (mostly through woods) or open.
record StratEdge(int A, int B, string Kind, float Meters, float Cost, ImmutableArray<int> Path);
