// The body is aboard the dropship and moves in its frame: from when the server seats it there until it steps out of a door.
bool InCraft => Seat >= 3 && LeftAt < SeatAt;
