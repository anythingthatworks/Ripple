// Acceleration toward a black hole at `center`: inverse-square, softened near the middle so it stays finite.
Vector2 BlackHolePull(Vector2 position, Vector2 center, float mass)
{
    const float Softening = 40f;
    var offset = center - position;
    var distanceSquared = offset.LengthSquared();
    if (distanceSquared < 0.0001f) return Vector2.Zero;
    return Vector2.Normalize(offset) * mass / (distanceSquared + Softening * Softening);
}
