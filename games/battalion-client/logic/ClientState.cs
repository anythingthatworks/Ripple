// What this client reports every frame (the server's NetClient fields; yaws clockwise from north, except the dropship's,
// which are Godot's). Aboard the dropship Position and Yaw are in its frame; its pilot reports where it is, and Roll. Kit: what he chose to carry.
record ClientState(string Name, Vector3 Position, Vector3 Velocity, float Yaw, float Pitch, float AimYaw, float AimPitch, float Roll, string Kit = "rifle");
