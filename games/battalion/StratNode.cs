// A point that matters for grand strategy: town, factory, oil, bridge, crossroads, supply (an entry road) or hill. Tile: its
// centre hex; Size: how many hexes it covers; Height: ground height at its centre (m); Prominence: for a hill, how far it
// stands above the ground around it (m); Obj: the objective it is, else -1; Side: for a supply road, the side it supplies,
// else -1. SupplyPath and SupplyCost, one per side: the hexes of the cheapest truck route from it back to that side's supply
// (empty where none) and its effort (-1 where none). Lean: the side whose supply is easier to reach (-1: neither).
record StratNode(int Id, string Kind, int Tile, int Size, float Height, float Prominence, int Obj, int Side = -1,
    ImmutableArray<ImmutableArray<int>> SupplyPath = default, ImmutableArray<float> SupplyCost = default, int Lean = -1);
