// Elastic collision between two circles, with mass proportional to area.
// Returns the velocities unchanged if the circles are already moving apart.
(Vector2 A, Vector2 B) BounceVelocities(Vector2 posA, Vector2 velA, float radiusA, Vector2 posB, Vector2 velB, float radiusB)
{
    Vector2 normal = posB - posA;
    if (normal.LengthSquared() < 0.0001f) return (velA, velB);
    normal = Vector2.Normalize(normal);
    float approach = Vector2.Dot(velA - velB, normal);
    if (approach <= 0) return (velA, velB);
    float massA = radiusA * radiusA;
    float massB = radiusB * radiusB;
    float impulse = 2 * approach / (massA + massB);
    return (velA - normal * impulse * massB, velB + normal * impulse * massA);
}
