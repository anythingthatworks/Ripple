// What clients draw for one soldier, tank, gun or truck. Pose: 0 still, 1 moving, 2 dug in, 3 firing. It slides from
// (FromX, FromZ, FromYaw) to (X, Z, Yaw) over the tick, as the server moves its hit box (Phase says how far).
record NetBodyView(UnitType Kind, int Side, float X, float Z, float Yaw, bool Alive, int Platoon, int Pose, float FromX, float FromZ, float FromYaw);
