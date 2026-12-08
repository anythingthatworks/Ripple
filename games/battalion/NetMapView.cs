// The battlefield as clients build it: hex grid size, metres between hex centres, terrain per hex, road links (pairs of
// hexes), entry roads, objectives, and where the players start (metres).
record NetMapView(int W, int H, float HexMeters, ImmutableArray<byte> Elev, ImmutableArray<bool> Forest, ImmutableArray<bool> River,
    ImmutableArray<bool> Lake, ImmutableArray<bool> Bridge, ImmutableArray<bool> Road, ImmutableArray<Feature> Feat, ImmutableArray<int> RoadLinks,
    ImmutableArray<int> Entries, float StartX, float StartZ, int Seed, float LevelMeters, float HillMeters);
