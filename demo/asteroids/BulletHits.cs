// A bullet touching an asteroid destroys both and records the hit on the asteroid.
void BulletHits(Written<float> DeltaTime)
{
    var hitRocks = ImmutableHashSet<Entity>.Empty;
    foreach (var (bullet, _) in Bullet)
    {
        foreach (var (rock, size) in AsteroidSize)
        {
            if (hitRocks.Contains(rock)) continue;
            if (!CirclesOverlap(Position[bullet], Radius[bullet], Position[rock], Radius[rock])) continue;
            hitRocks = hitRocks.Add(rock);
            Hit[rock] = new AsteroidHit(Position[rock], Velocity[rock], size);
            Destroy(rock);
            Destroy(bullet);
            break;
        }
    }
}
