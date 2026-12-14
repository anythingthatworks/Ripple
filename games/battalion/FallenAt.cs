// A dead soldier or a wrecked vehicle: where it lies (metres), which way it faces (and its turret), whether he carried the rocket launcher, and when it fell.
record FallenAt(float X, float Z, float Yaw, float Turret, UnitType Kind, int Side, bool Rocket, float T);
