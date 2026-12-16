// The players' dropship: where it is and how it moves and leans (from its pilot; Godot's yaw, pitch and roll), and where
// its two door guns and its chin gun point relative to the hull (from their gunners).
record CraftState(Vector3 Position, Vector3 Velocity, float Yaw, float Pitch, float Roll, float GunLYaw, float GunLPitch, float GunRYaw, float GunRPitch,
    float ChinYaw = 0, float ChinPitch = -0.15f);
