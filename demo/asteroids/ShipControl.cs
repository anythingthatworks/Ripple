// Left/Right rotate, Up thrusts. A little drag keeps the ship controllable.
void ShipControl(ref float Rotation, ref Vector2 Velocity, in ShipInfo Ship)
{
    const float TurnSpeed = 3.5f;
    const float Thrust = 250f;
    const float Drag = 0.6f;

    if (Keys.Down(Key.Left)) Rotation -= TurnSpeed * DeltaTime;
    if (Keys.Down(Key.Right)) Rotation += TurnSpeed * DeltaTime;
    if (Keys.Down(Key.Up)) Velocity += Heading(Rotation) * Thrust * DeltaTime;
    //Velocity *= MathF.Max(0, 1 - Drag * DeltaTime);
}
