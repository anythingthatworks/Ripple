void Integrate(ref Vector2 Position, in Vector2 Velocity)
{
    Position += Velocity * DeltaTime;
}
