// Asteroids and bullets that cross a black hole's event horizon vanish: no points, no pieces.
void Swallow(Written<float> DeltaTime, Entity e, in bool BlackHole)
{
    var center = Position[e];
    foreach (var (rock, _) in AsteroidSize)
        if (Vector2.Distance(Position[rock], center) < EventHorizon) Destroy(rock);
    foreach (var (bullet, _) in Bullet)
        if (Vector2.Distance(Position[bullet], center) < EventHorizon) Destroy(bullet);
}
