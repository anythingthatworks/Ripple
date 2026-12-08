// How the player's body should move this frame: horizontal velocity, a jump, where it looks, and whether it is under
// control (not while down or seated), and what it holds (Tool).
record PlayerCmd(Vector3 Velocity, bool Jump, float Yaw, float Pitch, bool OnFoot, int Tool);
