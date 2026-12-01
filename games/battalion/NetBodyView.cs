// What clients draw for one soldier, tank, gun or truck. Pose: 0 still, 1 moving, 2 dug in, 3 firing.
record NetBodyView(UnitType Kind, int Side, float X, float Z, float Yaw, bool Alive, int Platoon, int Pose);
