// The IFV's arcade handling for one frame: throttle and brake change the speed, steering turns it (less when slow, reversed
// when reversing). Rivers stop it at the bank; if it ends up in the water anyway it can wade out slowly.
(float Speed, float Yaw) DriveStep(float speed, float yaw, Controls c, Vector3 at, WaterMap water, float dt)
{
    const float MaxFwd = 18f, MaxBack = 6f, Accel = 6f, Brake = 14f, TurnRate = 0.9f;
    if (c.Move.Y > 0) speed = Toward(speed, MaxFwd, (speed < 0 ? Brake : Accel) * dt);
    else if (c.Move.Y < 0) speed = Toward(speed, -MaxBack, (speed > 0 ? Brake : Accel) * dt);
    else speed = Toward(speed, 0, 3f * dt);
    if (c.Brake) speed = Toward(speed, 0, Brake * 2 * dt);
    float steer = -c.Move.X;
    yaw += steer * TurnRate * Math.Clamp(MathF.Abs(speed) / 5f, 0.35f, 1f) * (speed < -0.1f ? -1 : 1) * dt;
    Vector3 next = at + Forward(yaw) * speed * dt * 4;
    bool dry = Drivable(water, at.X, at.Z);
    if (dry && !Drivable(water, next.X, next.Z)) speed = 0;
    if (!dry) speed = Math.Clamp(speed, -4, 4);
    return (speed, yaw);
}
