// This client's player as the server sees it: its seat (0 on foot, 1 driving, 2 gunner), health, and whether it is down.
record PlayerInfo(bool Exists, int Seat, float Health, bool Down);
