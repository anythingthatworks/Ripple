// Asteroids bounce off each other. Collisions use last frame's positions: Integrate reads Velocity and
// writes Position, so reading the current Position here would close a cycle.
void AsteroidBounce()
{
    var rocks = AsteroidSize.Select(r => r.Entity).ToImmutableArray();
    for (var i = 0; i < rocks.Length; i++)
    {
        for (var j = i + 1; j < rocks.Length; j++)
        {
            var a = rocks[i];
            var b = rocks[j];
            var posA = Previous(Position)[a];
            var posB = Previous(Position)[b];
            if (!CirclesOverlap(posA, Radius[a], posB, Radius[b])) continue;
            var (velA, velB) = BounceVelocities(posA, Velocity[a], Radius[a], posB, Velocity[b], Radius[b]);
            Velocity[a] = velA;
            Velocity[b] = velB;
        }
    }
}
