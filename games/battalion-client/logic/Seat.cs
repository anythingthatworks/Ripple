// 0 on foot, 1 driving, 2 in the turret: the server decides who sits where.
int Seat => Server.Me.Exists ? Server.Me.Seat : 0;
