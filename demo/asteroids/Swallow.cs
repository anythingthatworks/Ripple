// Asteroids and bullets that cross a black hole's event horizon vanish: no points, no pieces.
void Swallow(Written<float> DeltaTime, Entity e, in bool BlackHole)
{
    Vector2 center = Position[e];
    foreach ((Entity rock, Size _) in AsteroidSize)
        if (Vector2.Distance(Position[rock], center) < EventHorizon) Destroy(rock);
    foreach ((Entity bullet, bool _) in Bullet)
        if (Vector2.Distance(Position[bullet], center) < EventHorizon) Destroy(bullet);
}
