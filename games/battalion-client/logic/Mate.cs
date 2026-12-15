// A player as the server last said: his network id, name, where he is (aboard the gunship, in its frame), his kit, health, how long he has
// left to bleed (-1: not downed), whether he is dead, his seat, whether he leads the squad, and who is dragging him (-1: nobody).
record Mate(int Client, string Name, Vector3 Position, string Kit, float Health, float Bleed, bool Down, int Seat, bool Leader, int Dragger);
