// Where the physics engine put things after the last frame: the host moves the bodies, the program decides how they should
// move. Yaws are Godot's rotation about Y (counter-clockwise from -Z, radians); Eye is the player's camera, Muzzle and
// MuzzleDir the IFV's gun; HullPitch and HullRoll the hull's tilt on the ground.
record BodyReport(Vector3 Player, Vector3 PlayerVelocity, bool OnFloor, Vector3 Eye, Vector3 Vehicle, Vector3 VehicleVelocity,
    float VehicleYaw, float HullPitch, float HullRoll, Vector3 Turret, Vector3 Muzzle, Vector3 MuzzleDir);
