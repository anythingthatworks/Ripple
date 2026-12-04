// A round that went off, for clients to fly and draw: where and how fast it left the muzzle, when (Time), and Seq so each
// is drawn once.
record RoundFx(long Seq, float T, string Kind, int Side, float PX, float PY, float PZ, float VX, float VY, float VZ);
