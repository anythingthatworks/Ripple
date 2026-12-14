// A trench on a hex: a line of posts (metres), one for each man of a squad, dug in front of where the squad stands and facing Yaw. Joined: whether post i is
// connected to the next (else each is a hole of its own: a building or a tree stands in between). Stage: how far it is dug: 0 marked out, 1 a scrape to lie in,
// 2 waist deep, 3 chest high (TrenchDepth). It stays when the squad leaves; whoever holds the hex next uses it and digs on.
record Dugout(int Tile, float Yaw, int Stage, ImmutableArray<Vector2> Posts, ImmutableArray<bool> Joined);
