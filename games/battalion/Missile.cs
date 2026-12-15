// A missile from the off-map site after the gunship: where it is, its velocity, and the flare it chases instead (Decoy; Fooled false: the gunship).
record Missile(long Id, Vector3 P, Vector3 V, bool Fooled = false, Vector3 Decoy = default, float Age = 0);
