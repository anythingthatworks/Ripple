// Obstacles by 25 m cell (an obstacle is in every cell it overlaps), so a round only tests what is near its path.
record ObstacleGrid(float Cell, int GW, int GH, ImmutableArray<ImmutableArray<Obstacle>> Cells);
