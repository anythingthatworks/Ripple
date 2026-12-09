// This client's player as the server sees it: its seat (0 on foot, 1 driving, 2 gunner; aboard the dropship 3 pilot, 4 and 5
// the left and right door guns, 6 walking around inside, 7 on a bench), health, and whether it is down.
record PlayerInfo(bool Exists, int Seat, float Health, bool Down);
