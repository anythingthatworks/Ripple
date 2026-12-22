// Back from the dead at once, on foot a hundred metres from the gunship's pad (where a new gunship comes), side by side: a walk to get aboard. Killed
// in the killhouse, back at once outside its main door (south), to go in again.
void Respawn(Changed<bool> Down)
{
    if (Down.New)
    {
        DiedInKillhouse = Server.KillX != 0 && MathF.Abs(Body.Player.X - Server.KillX) < 25 && MathF.Abs(Body.Player.Z - Server.KillZ) < 17;
        return;
    }
    RespawnPlace = DiedInKillhouse
        ? new Place(Time, Server.KillX + 3 + (Server.MyId % 3) * 1.5f, Server.KillZ + 21)
        : new Place(Time, Server.StartX - 18 - 100 + (Server.MyId % 6) * 3, Server.StartZ + 4 + (Server.MyId / 6 % 3) * 3);
}
