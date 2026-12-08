// Puts a ship to the right of the middle whenever there is none, unless the game is over. Asteroids enter from the top
// and left edges, so this side starts clear.
void SpawnShip(bool ShipMissing)
{
    if (!ShipMissing) return;

    Entity ship = Spawn();
    Position[ship] = new Vector2(ScreenWidth * 0.75f, ScreenHeight / 2f);
    Velocity[ship] = Vector2.Zero;
    Rotation[ship] = -MathF.PI / 2;
    ShieldUntil[ship] = Time + ShieldSeconds;
    Ship[ship] = true;
}
