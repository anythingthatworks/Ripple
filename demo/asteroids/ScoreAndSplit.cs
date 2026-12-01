// Every hit scores its points, and large asteroids split into two medium ones, medium into two small.
void ScoreAndSplit(Entity e, Written<AsteroidHit> Hit)
{
    var hit = Hit.Value;
    Score += Points(hit.Size);
    if (hit.Size == Size.Small) return;
    var size = hit.Size - 1;
    var radius = AsteroidRadius(size);
    // Chaos keys: where the hit happened, then the piece. The same hit always splits the same way.
    var angle = ChaosRange(0, MathF.Tau, hit.Position, 1);
    for (var i = 0; i < 2; i++)
    {
        var direction = Heading(angle + i * MathF.PI);
        var piece = Spawn();
        Position[piece] = hit.Position + direction * radius * 0.7f;
        Velocity[piece] = hit.Velocity * 0.6f + direction * ChaosRange(50, 100, hit.Position, i, 2);
        Rotation[piece] = angle + i;
        AsteroidSize[piece] = size;
    }
}
