// How the player's body should move this frame: horizontal velocity, a jump, where it looks, and whether it is under
// control (not while down or seated), and what it holds (Tool). Frame 1: the body is aboard the dropship and moves in its
// frame; Pinned: it is held at PinAt there (in the cockpit, at a door gun, on a bench). Eye: how high the eyes are (lower crouching, low prone or downed). Sway: where the gun points off the view (radians, X right, Y up).
record PlayerCmd(Vector3 Velocity, bool Jump, float Yaw, float Pitch, bool OnFoot, int Tool, int Frame, bool Pinned, Vector3 PinAt, float Eye = 1.62f, Vector2 Sway = default);
