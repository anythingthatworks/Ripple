// Where a player is and looks (as the client reports it), and its seat: 0 on foot, 1 driving, 2 in the turret, and aboard the
// dropship 3 flying it, 4 and 5 on the left and right door guns, 6 walking around inside, 7 on a bench. Aboard, Position and
// Yaw are in the dropship's own frame.
// Stance on foot: 0 standing, 1 crouching, 2 prone.
record PlayerPose(Vector3 Position, float Yaw, float Pitch, int Seat, int Stance = 0);
