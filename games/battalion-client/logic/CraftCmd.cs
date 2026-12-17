// The dropship this frame: Fly when this client pilots it (the host moves it with Velocity and turns it to Yaw, Pitch and
// Roll), and this client's seat and door gun aim (relative to the door, radians).
record CraftCmd(bool Fly, Vector3 Velocity, float Yaw, float Pitch, float Roll, int Seat, float GunYaw, float GunPitch, float ViewPitch = 0);
