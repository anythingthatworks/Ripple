// What a side knows about one enemy unit: where it was last (Tile), when (T), whether it is seen now or only heard (an area
// of ErrR hexes around Tile), by whom, and how strong it looked.
record Contact(int Id, UnitType Type, int Side, int Tile, float FirstT, float MovedT, float T, bool Seen, bool Heard,
    ImmutableArray<int> Sources, float Strength, float InViewT, int ErrR);
