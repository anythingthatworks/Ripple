// Back on your feet at the start after being downed, or on a new map.
void Respawn(Changed<bool> Down)
{
    if (Down.New) return;
    RespawnPlace = StartPlace(Server, Time);
}
