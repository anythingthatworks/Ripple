// Where the body is held aboard: on the bench it took, at its station, or (carried aboard downed) lying on the floor of the bay.
Vector3 PinAt => Seat == 7 ? (Downed || BenchSpot == Vector3.Zero ? new Vector3(0.6f - Server.MyId % 3 * 0.6f, 0.62f, 1.6f) : BenchSpot) : StationSpot(Seat);
