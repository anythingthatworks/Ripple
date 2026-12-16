// Back from the dead at once, on foot a hundred metres from the gunship's pad (where a new gunship comes), side by side: a walk to get aboard.
void Respawn(Changed<bool> Down)
{
    if (Down.New) return;
    RespawnPlace = new Place(Time, Server.StartX - 18 - 100 + (Server.MyId % 6) * 3, Server.StartZ + 4 + (Server.MyId / 6 % 3) * 3);
}
