// Space fires a bullet from the ship's nose; firing pushes the ship back a little.
// The recoil writes the ship's Velocity, which Integrate reads to update Position, so the bullet starts from
// the ship's position at the end of the previous frame (reading the current one would be a cycle).
void FireBullets()
{
    if (!Keys.Pressed(Key.Space)) return;

    foreach (var (ship, _) in Ship)
    {
        var direction = Heading(Rotation[ship]);
        var bullet = Spawn();
        Position[bullet] = Previous(Position)[ship] + direction * 16;
        Velocity[bullet] = direction * 480;
        Lifetime[bullet] = 1.1f;
        Radius[bullet] = 2;
        Bullet[bullet] = true;
        Velocity[ship] -= 10*Heading(Rotation[ship]);
    }
}

