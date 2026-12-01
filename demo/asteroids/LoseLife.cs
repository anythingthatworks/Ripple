// A crashed ship is removed and costs a life; a fresh one appears when ShipMissing turns true.
void LoseLife(Entity e, Written<ShipHit> Crash)
{
    Destroy(e);
    Lives -= 1;
}
