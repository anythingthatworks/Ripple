// Left/Right rotate, Up thrusts. A little drag keeps the ship controllable.
void ShipControl(Written<float> DeltaTime, ref float Rotation, ref Vector2 Velocity, in ShipInfo Ship)
{
    const float TurnSpeed = 3.5f;
    const float Thrust = 250f;
    const float Drag = 0.6f;

    var dt = DeltaTime.Value;
    if (KeyLeft) Rotation -= TurnSpeed * dt;
    if (KeyRight) Rotation += TurnSpeed * dt;
    if (KeyUp) Velocity += Heading(Rotation) * Thrust * dt;
    //Velocity *= MathF.Max(0, 1 - Drag * dt);
}
