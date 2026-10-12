// A hit ship is removed; SpawnShip puts a fresh one in the middle unless the game is over.
void DestroyShip()
{
    foreach (var hit in ShipHits)
        Destroy(hit.Ship);
}
