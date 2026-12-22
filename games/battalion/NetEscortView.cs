// The escort dropship for clients: where it is (zero: not out), its heading, the spot it fires on and whether it is firing on it now, its rounds.
record NetEscortView(Vector3 P, float Yaw, Vector3 Aim, bool Engaging, ImmutableArray<EscortShot> Shots);
