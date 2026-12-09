// Where the physics engine put things after the last frame: the host moves the bodies, the program decides how they should
// move. Yaws are Godot's rotation about Y (counter-clockwise from -Z, radians); Eye is the player's camera, Muzzle and
// MuzzleDir the IFV's gun; HullPitch and HullRoll the hull's tilt on the ground. The dropship: Craft is where it is (the
// ground under its middle when landed), CraftAgl how high above the ground; Aboard is the player's body in the dropship's
// own frame (-Z its nose, Y up from the ground under it), even when outside it; ViewDir the way the player's view looks,
// in the world; GunMuzzle and GunDir the door gun of the player's seat (the left one when not on a gun).
record BodyReport(Vector3 Player, Vector3 PlayerVelocity, bool OnFloor, Vector3 Eye, Vector3 Vehicle, Vector3 VehicleVelocity,
    float VehicleYaw, float HullPitch, float HullRoll, Vector3 Turret, Vector3 Muzzle, Vector3 MuzzleDir,
    Vector3 Craft, Vector3 CraftVelocity, float CraftYaw, float CraftPitch, float CraftRoll, float CraftAgl, Vector3 Aboard,
    Vector3 ViewDir, Vector3 GunMuzzle, Vector3 GunDir);
