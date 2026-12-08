// Everything that moves falls toward the black holes, moves, and wraps around the screen edges.
void Move(Written<float> DeltaTime, ref Vector2 Position, ref Vector2 Velocity)
{
    float dt = DeltaTime.Value;
    foreach (Vector2 hole in BlackHoles)
        Velocity += BlackHolePull(Position, hole, BlackHoleMass) * dt;
    Position = Wrap(Position + Velocity * dt, ScreenWidth, ScreenHeight);
}
