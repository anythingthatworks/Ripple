// The dropship's arcade flight for one frame: it hovers on its fans. Move pushes it forward (W, faster with dash) or back
// and sideways, Lift climbs or descends, turn is how far it yaws this frame. It speeds up and slows down at a steady rate,
// noses down as it goes forward and banks into strafes and turns. On the ground it stays put until it lifts off.
CraftFlight FlyStep(CraftFlight f, Vector2 move, float lift, bool dash, float turn, float agl, float dt)
{
    const float Cruise = 32, Dash = 60, Back = 12, Strafe = 14, Climb = 10, Accel = 9, VAccel = 7;
    float yaw = WrapAngle(f.Yaw + turn);
    Vector3 fwd = Forward(yaw);
    Vector3 right = new Vector3(MathF.Cos(yaw), 0, -MathF.Sin(yaw));
    bool landed = agl < 0.05f && lift <= 0;
    Vector3 target = landed ? Vector3.Zero : fwd * move.Y * (move.Y > 0 ? (dash ? Dash : Cruise) : Back) + right * move.X * Strafe;
    Vector3 flat = new Vector3(f.Velocity.X, 0, f.Velocity.Z);
    Vector3 change = target - flat;
    float most = Accel * dt;
    if (change.Length() > most) change = Vector3.Normalize(change) * most;
    flat += change;
    float vy = Toward(f.Velocity.Y, lift * Climb, VAccel * dt);
    float ahead = Vector3.Dot(flat, fwd), aside = Vector3.Dot(flat, right);
    float rate = dt > 0 ? Math.Clamp(turn / dt, -2, 2) : 0;
    float pitchTo = landed ? 0 : Math.Clamp(-0.006f * ahead - 0.1f * move.Y, -0.4f, 0.3f);
    float rollTo = landed ? 0 : Math.Clamp(-0.02f * aside + 0.2f * rate, -0.55f, 0.55f);
    float ease = MathF.Min(1, 3 * dt);
    return new CraftFlight(new Vector3(flat.X, vy, flat.Z), yaw, f.Pitch + (pitchTo - f.Pitch) * ease, f.Roll + (rollTo - f.Roll) * ease);
}
