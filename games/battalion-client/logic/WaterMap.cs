// The hexes a vehicle cannot enter (rivers without a bridge), and the grid they are on.
record WaterMap(int W, int H, float HexMeters, ImmutableArray<bool> Blocked);
