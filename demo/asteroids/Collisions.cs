// Collisions between asteroids, and between bullets and asteroids.
void Collisions(Written<float> DeltaTime)
{
    // Asteroids bounce off each other.
    var rocks = AsteroidSize.Select(r => r.Entity).ToImmutableArray();
    for (var i = 0; i < rocks.Length; i++)
    {
        for (var j = i + 1; j < rocks.Length; j++)
        {
            var a = rocks[i];
            var b = rocks[j];
            if (!CirclesOverlap(Position[a], Radius[a], Position[b], Radius[b])) continue;
            var (velA, velB) = BounceVelocities(Position[a], Velocity[a], Radius[a], Position[b], Velocity[b], Radius[b]);
            Velocity[a] = velA;
            Velocity[b] = velB;
        }
    }

    // A bullet touching an asteroid destroys both and records the hit on the asteroid.
    var hitRocks = ImmutableHashSet<Entity>.Empty;
    foreach (var (bullet, _) in Bullet)
    {
        foreach (var (rock, size) in AsteroidSize)
        {
            if (hitRocks.Contains(rock)) continue;
            if (!CirclesOverlap(Position[bullet], BulletRadius, Position[rock], Radius[rock])) continue;
            hitRocks = hitRocks.Add(rock);
            Hit[rock] = new AsteroidHit(Position[rock], Velocity[rock], size);
            Destroy(rock);
            Destroy(bullet);
            break;
        }
    }
}
