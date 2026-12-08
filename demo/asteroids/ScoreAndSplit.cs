// Every hit scores its points, and large asteroids split into two medium ones, medium into two small.
void ScoreAndSplit(Entity e, Written<AsteroidHit> Hit)
{
    AsteroidHit hit = Hit.Value;
    Score += Points(hit.Size);
    if (hit.Size == Size.Small) return;
    Size size = hit.Size - 1;
    float radius = AsteroidRadius(size);
    // Chaos keys: where the hit happened, then the piece. The same hit always splits the same way.
    float angle = ChaosRange(0, MathF.Tau, hit.Position, 1);
    for (int i = 0; i < 2; i++)
    {
        Vector2 direction = Heading(angle + i * MathF.PI);
        Entity piece = Spawn();
        Position[piece] = hit.Position + direction * radius * 0.7f;
        Velocity[piece] = hit.Velocity * 0.6f + direction * ChaosRange(50, 100, hit.Position, i, 2);
        Rotation[piece] = angle + i;
        AsteroidSize[piece] = size;
    }
}
