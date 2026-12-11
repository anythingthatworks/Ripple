// A point that matters for grand strategy: town, factory, oil, bridge, crossroads, supply (an entry road) or hill. Tile: its
// centre hex; Size: how many hexes it covers; Height: ground height at its centre (m); Prominence: for a hill, how far it
// stands above the ground around it (m); Obj: the objective it is, else -1; Side: for a supply road, the side it supplies,
// else -1. SupplyNext and SupplyCost, one per side: the next point on its best way back to that side's supply (-1 at a
// supply road of that side, or where none can be reached) and the effort of the whole way (-1 where none).
record StratNode(int Id, string Kind, int Tile, int Size, float Height, float Prominence, int Obj, int Side = -1,
    ImmutableArray<int> SupplyNext = default, ImmutableArray<float> SupplyCost = default);
