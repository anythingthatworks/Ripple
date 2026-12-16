// The killhouse around (kx, kz): four rooms (north-west, north-east, south-west, south-east) with a door into the outside on every side and a doorway
// between neighbouring rooms.
ImmutableArray<DrillWall> KillhouseWalls(float kx, float kz)
{
    float[][] w =
    [
        [-12, -8, 4, -8], [6, -8, 12, -8],      // north, its door at x 4..6
        [-12, 8, 1, 8], [3, 8, 12, 8],          // south, its door at x 1..3
        [-12, -8, -12, 3], [-12, 5, -12, 8],    // west, its door at z 3..5
        [12, -8, 12, -5], [12, -3, 12, 8],      // east, its door at z -5..-3
        [-12, 0, -7.5f, 0], [-6, 0, 6, 0], [7.5f, 0, 12, 0], // across the middle, two doorways
        [0, -8, 0, -5], [0, -3.5f, 0, 0],       // between the north rooms
        [-4, 0, -4, 4.5f], [-4, 6, -4, 8],      // between the south rooms
    ];
    return [.. w.Select(s => new DrillWall(kx + s[0], kz + s[1], kx + s[2], kz + s[3]))];
}
