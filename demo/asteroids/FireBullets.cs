// Fire a bullet from the ship's nose; firing pushes the ship back a little.
void FireBullets(bool CanFire)
{
    if (!CanFire) return;

    foreach ((Entity ship, bool _) in Ship)
    {
        Vector2 direction = Heading(Rotation[ship]);
        Entity bullet = Spawn();
        Position[bullet] = Position[ship] + direction * 16;
        Velocity[bullet] = direction * 480;
        Lifetime[bullet] = 1.1f;
        Bullet[bullet] = true;
        Velocity[ship] -= 10 * direction;
    }
}
