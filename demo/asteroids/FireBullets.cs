// Space fires a bullet from the ship's nose; firing pushes the ship back a little.
void FireBullets(bool KeySpace)
{
    if (!KeySpace) return;

    foreach (var (ship, _) in Ship)
    {
        var direction = Heading(Rotation[ship]);
        var bullet = Spawn();
        Position[bullet] = Position[ship] + direction * 16;
        Velocity[bullet] = direction * 480;
        Lifetime[bullet] = 1.1f;
        Radius[bullet] = 2;
        Bullet[bullet] = true;
        Velocity[ship] -= 10 * direction;
    }
}
