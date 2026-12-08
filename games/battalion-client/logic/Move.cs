// Every frame: looking and aiming, zoom, the body's wished velocity on foot, and the IFV's speed and heading when driving.
void Move(Written<float> DeltaTime)
{
    float dt = DeltaTime.Value;
    Controls c = Wants;
    int seat = Seat;
    if (!Overview)
    {
        if (seat == 0)
        {
            LookYaw = c.Aim ? c.AimYawTo : LookYaw - c.Look.X * Sens;
            LookPitch = Math.Clamp(c.Aim ? c.AimPitchTo : LookPitch - c.Look.Y * Sens, -1.45f, 1.45f);
        }
        else if (seat == 2)
        {
            AimYaw = c.Aim ? c.AimYawTo : AimYaw - c.Look.X * Sens;
            AimPitch = Math.Clamp(c.Aim ? c.AimPitchTo : AimPitch - c.Look.Y * Sens, -0.15f, 0.9f);
        }
        else if (seat == 1) ChaseYaw -= c.Look.X * Sens;
    }
    Zoom += ((c.Zoom ? 1 : 0) - Zoom) * MathF.Min(1, dt * 14);
    PlayerVelocity = seat == 0 && !Down ? Walk(Body.PlayerVelocity, Body.OnFloor, c.Move, c.Sprint, LookYaw, dt) : Vector3.Zero;
    if (seat == 1)
        (Speed, DriveYaw) = DriveStep(Speed, DriveYaw, c, Body.Vehicle, Water, dt);
    else
    {
        Speed = 0;
        DriveYaw = Body.VehicleYaw;
    }
}
