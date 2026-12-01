// Everything that moves falls toward the black holes, moves, and wraps around the screen edges.
void Move(Written<float> DeltaTime, ref Vector2 Position, ref Vector2 Velocity)
{
    var dt = DeltaTime.Value;
    foreach (var hole in BlackHoles)
        Velocity += BlackHolePull(Position, hole, BlackHoleMass) * dt;
    Position = Wrap(Position + Velocity * dt, ScreenWidth, ScreenHeight);
}
