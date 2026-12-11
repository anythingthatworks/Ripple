// A point that matters for grand strategy: town, factory, oil, bridge, crossroads, supply (an entry road) or hill. Tile: its
// centre hex; Size: how many hexes it covers; Height: ground height at its centre (m); Prominence: for a hill, how far it
// stands above the ground around it (m); Obj: the objective it is, else -1.
record StratNode(int Id, string Kind, int Tile, int Size, float Height, float Prominence, int Obj);
