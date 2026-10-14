// Everything moves, and wraps around the screen edges.
void Integrate(Written<float> DeltaTime, ref Vector2 Position, in Vector2 Velocity)
{
    Position = Wrap(Position + Velocity * DeltaTime.Value, ScreenWidth, ScreenHeight);
}
