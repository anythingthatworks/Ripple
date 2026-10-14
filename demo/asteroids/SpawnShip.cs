// Puts a ship to the right of the black hole whenever there is none, unless the game is over. Asteroids enter from
// the top and left edges, so this side starts clear.
void SpawnShip(Written<float> DeltaTime)
{
    if (Ship.Count > 0 || GameOver) return;

    var ship = Spawn();
    Position[ship] = new Vector2(ScreenWidth * 0.75f, ScreenHeight / 2f);
    Velocity[ship] = Vector2.Zero;
    Rotation[ship] = -MathF.PI / 2;
    Radius[ship] = 12;
    Ship[ship] = new ShipInfo(Invulnerable: 2f);
}
