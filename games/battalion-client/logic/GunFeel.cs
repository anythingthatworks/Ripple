// How a weapon handles: how far the crosshair drifts held still (radians), how far a shot kicks it, how much each shot adds to the drift (Bloom),
// and how fast (per second) it settles back. A faster-firing gun has less time to settle between shots, so bursts climb and spread.
record GunFeel(float Sway, float Kick, float Bloom, float Recover);
