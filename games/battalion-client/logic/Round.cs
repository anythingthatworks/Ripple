// One of this player's rounds in flight: a rifle bolt (220 m/s; the door gun's 250) or a cannon bolt (300 m/s), flying straight. Each frame it flies one step, which the host casts as a ray; Pending is that ray's id until the answer comes.
record Round(long Id, bool Cannon, Vector3 P, Vector3 V, float Age, long Pending);
