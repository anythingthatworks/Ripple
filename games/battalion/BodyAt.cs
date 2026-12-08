// Where a body is: it slides From → To over an AI tick (To is where it is now), turning from FromYaw to Yaw (clockwise from
// north). Kept for every body so bodies move on their own, at their own speed, instead of being placed in formation each
// tick. Pose, for drawing: 0 still, 1 moving, 2 dug in, 3 firing.
record BodyAt(Vector3 From, Vector3 To, float FromYaw, float Yaw, bool Alive, int Platoon, UnitType Kind, int Side, int Pose);
