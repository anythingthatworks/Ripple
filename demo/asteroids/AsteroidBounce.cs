// Asteroids bounce off each other.
void AsteroidBounce(Written<float> DeltaTime)
{
    var rocks = AsteroidSize.Select(r => r.Entity).ToImmutableArray();
    for (var i = 0; i < rocks.Length; i++)
    {
        for (var j = i + 1; j < rocks.Length; j++)
        {
            var a = rocks[i];
            var b = rocks[j];
            var posA = Position[a];
            var posB = Position[b];
            if (!CirclesOverlap(posA, Radius[a], posB, Radius[b])) continue;
            var (velA, velB) = BounceVelocities(posA, Velocity[a], Radius[a], posB, Velocity[b], Radius[b]);
            Velocity[a] = velA;
            Velocity[b] = velB;
        }
    }
}
