// What the server said, as the host parsed it from the network.
record ServerView(bool Connected, int MyId, int MapSeed, float StartX, float StartZ, float Width, float Depth, float SimTime, int Winner,
    PlayerInfo Me, VehicleInfo Vehicle, ImmutableArray<SideInfo> Sides, ImmutableArray<string> Events, ImmutableArray<EnemyBody> Enemies,
    CraftInfo Craft, ImmutableArray<Lase> Lases);
