// What this client reports about itself every frame (the server's NetClient fields; yaws clockwise from north).
record ClientState(string Name, Vector3 Position, Vector3 Velocity, float Yaw, float Pitch, float AimYaw, float AimPitch);
