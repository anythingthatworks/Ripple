// Where a player is and looks (as the client reports it), and its seat: 0 on foot, 1 driving, 2 in the turret.
record PlayerPose(Vector3 Position, float Yaw, float Pitch, int Seat);
