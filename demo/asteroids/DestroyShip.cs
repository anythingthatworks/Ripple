// A crashed ship is removed; SpawnShip puts a fresh one in unless the game is over.
void DestroyShip(Entity e, Written<ShipHit> Crash)
{
    Destroy(e);
}
