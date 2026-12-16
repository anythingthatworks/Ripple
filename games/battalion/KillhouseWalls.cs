// The killhouse around (kx, kz), 48 by 32 m: six rooms, three north and three south of a wall across the middle, with a door into the outside on every
// side (the main one south) and doorways between neighbouring rooms.
ImmutableArray<DrillWall> KillhouseWalls(float kx, float kz)
{
    float[][] w =
    [
        [-24, -16, 10, -16], [12, -16, 24, -16],                       // north, its door at x 10..12
        [-24, 16, 1, 16], [5, 16, 24, 16],                             // south, the main door at x 1..5
        [-24, -16, -24, 6], [-24, 8, -24, 16],                         // west, its door at z 6..8
        [24, -16, 24, -10], [24, -8, 24, 16],                          // east, its door at z -10..-8
        [-24, 0, -15, 0], [-13, 0, 3, 0], [5, 0, 17, 0], [19, 0, 24, 0], // across the middle, three doorways
        [-8, -16, -8, -9], [-8, -7, -8, 0],                            // between the north rooms
        [8, -16, 8, -5], [8, -3, 8, 0],
        [-10, 0, -10, 9], [-10, 11, -10, 16],                          // between the south rooms
        [10, 0, 10, 5], [10, 7, 10, 16],
    ];
    return [.. w.Select(s => new DrillWall(kx + s[0], kz + s[1], kx + s[2], kz + s[3]))];
}
