// A line a player drew on the hologram map: Id counts that player's strokes, Pts are world points (X, Z; Y unused), T when it was last added to.
record Stroke(int Client, int Id, ImmutableArray<Vector3> Pts, float T);
