// Downed: lying on the ground bleeding out, still fighting with the rifle, until a medic gets him up (or he dies).
bool Downed => Server.Me.Exists && !Server.Me.Down && Server.Me.Bleed >= 0;
