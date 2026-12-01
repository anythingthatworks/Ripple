// Where the black holes are.
ImmutableList<Vector2> BlackHoles => BlackHole.Select(h => Position[h.Entity]).ToImmutableList();
