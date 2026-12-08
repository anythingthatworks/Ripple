// Collisions between asteroids, and between bullets and asteroids.
void Collisions(Written<float> DeltaTime)
{
    // Asteroids bounce off each other.
    ImmutableArray<Entity> rocks = AsteroidSize.Select(r => r.Entity).ToImmutableArray();
    for (int i = 0; i < rocks.Length; i++)
    {
        for (int j = i + 1; j < rocks.Length; j++)
        {
            Entity a = rocks[i];
            Entity b = rocks[j];
            if (!CirclesOverlap(Position[a], Radius[a], Position[b], Radius[b])) continue;
            (Vector2 velA, Vector2 velB) = BounceVelocities(Position[a], Velocity[a], Radius[a], Position[b], Velocity[b], Radius[b]);
            Velocity[a] = velA;
            Velocity[b] = velB;
        }
    }

    // A bullet touching an asteroid destroys both and records the hit on the asteroid.
    ImmutableHashSet<Entity> hitRocks = ImmutableHashSet<Entity>.Empty;
    foreach ((Entity bullet, bool _) in Bullet)
    {
        foreach ((Entity rock, Size size) in AsteroidSize)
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
