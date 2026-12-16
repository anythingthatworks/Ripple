// What the server said, as the host parsed it from the network. Mates: every player (this one too); Spots: the enemy bodies spotted now.
record ServerView(bool Connected, int MyId, int MapSeed, float StartX, float StartZ, float Width, float Depth, float SimTime, int Winner,
    PlayerInfo Me, VehicleInfo Vehicle, ImmutableArray<SideInfo> Sides, ImmutableArray<string> Events, ImmutableArray<EnemyBody> Enemies,
    CraftInfo Craft, ImmutableArray<Lase> Lases, ImmutableArray<Mate> Mates, ImmutableArray<int> Spots, float UiX = 0, float UiZ = 0, float KillX = 0, float KillZ = 0);
