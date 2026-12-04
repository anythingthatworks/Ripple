// One of this player's rounds in flight: a rifle bullet (800 m/s) or a 25 mm cannon shell (1100 m/s), falling under
// gravity. Each frame it flies one step, which the host casts as a ray; Pending is that ray's id until the answer comes.
record Round(long Id, bool Cannon, Vector3 P, Vector3 V, float Age, long Pending);
