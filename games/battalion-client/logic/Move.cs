// Every frame: looking and aiming, zoom, the body's wished velocity on foot (or aboard), the IFV's speed and heading when
// driving, and the dropship's flight when piloting it.
void Move(Written<float> DeltaTime)
{
    float dt = DeltaTime.Value;
    Controls c = Wants;
    int seat = Seat;
    bool inCraft = InCraft;
    if (inCraft != LookLocal)
    {
        // into the dropship's frame or back out: the view keeps facing the same way
        LookYaw += inCraft ? -Body.CraftYaw : Body.CraftYaw;
        LookLocal = inCraft;
    }
    if (!Overview)
    {
        if (seat == 0 || seat >= 6)
        {
            LookYaw = c.Aim ? c.AimYawTo : LookYaw - c.Look.X * Sens;
            LookPitch = Math.Clamp(c.Aim ? c.AimPitchTo : LookPitch - c.Look.Y * Sens, -1.45f, 1.45f);
        }
        else if (seat == 2)
        {
            AimYaw = c.Aim ? c.AimYawTo : AimYaw - c.Look.X * Sens;
            AimPitch = Math.Clamp(c.Aim ? c.AimPitchTo : AimPitch - c.Look.Y * Sens, -0.15f, 0.9f);
        }
        else if (seat == 4 || seat == 5)
        {
            GunYaw = Math.Clamp(c.Aim ? c.AimYawTo : GunYaw - c.Look.X * Sens, -1.35f, 1.35f);
            GunPitch = Math.Clamp(c.Aim ? c.AimPitchTo : GunPitch - c.Look.Y * Sens, -1.1f, 0.6f);
        }
        else if (seat == 1) ChaseYaw -= c.Look.X * Sens;
    }
    Zoom += ((c.Zoom ? 1 : 0) - Zoom) * MathF.Min(1, dt * 14);
    PlayerVelocity = Walking ? Walk(Body.PlayerVelocity, Body.OnFloor, c.Move, c.Sprint, LookYaw, dt) : Vector3.Zero;
    if (seat == 1)
        (Speed, DriveYaw) = DriveStep(Speed, DriveYaw, c, Body.Vehicle, Water, dt);
    else
    {
        Speed = 0;
        DriveYaw = Body.VehicleYaw;
    }
    if (seat == 3 && inCraft)
    {
        float turn = Overview ? 0 : c.Aim ? Math.Clamp(WrapAngle(c.AimYawTo - Flight.Yaw), -0.9f * dt, 0.9f * dt) : -c.Look.X * Sens;
        Flight = FlyStep(Flight, Overview ? Vector2.Zero : c.Move, Overview ? 0 : c.Lift, c.Sprint, turn, Body.CraftAgl, dt);
    }
    else Flight = new CraftFlight(Body.CraftVelocity, Body.CraftYaw, Body.CraftPitch, Body.CraftRoll);
}
