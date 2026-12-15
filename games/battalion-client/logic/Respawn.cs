// Back on your feet after being downed, or on a new map: aboard the gunship when there is one (the server seats you there), else at the start.
void Respawn(Changed<bool> Down)
{
    if (Down.New) return;
    if (Server.Craft.Exists && !Server.Craft.Lost) return;
    RespawnPlace = StartPlace(Server, Time);
}
