// Where a body is: it slides From → To over an AI tick (To is where it is now), facing Yaw (clockwise from north). Kept for
// every body so bodies move on their own, at their own speed, instead of being placed in formation each tick.
record BodyAt(Vector3 From, Vector3 To, float Yaw, bool Alive, int Platoon, UnitType Kind, int Side);
