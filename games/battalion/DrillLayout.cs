// The practice areas of a battlefield (Seed): the killhouse's middle (Kx, Kz; 24 m east to west, 16 north to south) and walls, the UI area where
// the bots stand (Ux, Uz; its men 70 m north), and the gunship's pad (PadX, PadZ).
record DrillLayout(int Seed, float Kx, float Kz, float Ux, float Uz, float PadX, float PadZ, ImmutableArray<DrillWall> Walls);
