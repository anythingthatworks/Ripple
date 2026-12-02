// A ray the program asks the host to cast (the host has the physics and the drawn bodies). Kind: "rifle" and "cannon" are
// shots, "los" asks whether Target can be seen.
record RayQuery(long Id, string Kind, Vector3 From, Vector3 Dir, float Range, int Target);
