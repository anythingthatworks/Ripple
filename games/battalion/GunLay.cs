// Where a tank or SPG at p must lay its gun to hit a point at: the turret's heading (clockwise from north) and the barrel's
// elevation, straight at it for a tank, lobbed for an SPG (the arc ArmRound fires).
(float Turret, float Gun) GunLay(UnitType kind, Vector3 p, Vector3 at)
{
    Vector3 d = at - p;
    float flat = MathF.Max(1, new Vector2(d.X, d.Z).Length());
    float yaw = MathF.Atan2(d.X, -d.Z);
    if (kind != UnitType.Art) return (yaw, Math.Clamp(MathF.Atan2(d.Y - 2, flat), -0.17f, 0.35f));
    float time = 4 + d.Length() / 300;
    return (yaw, Math.Clamp(MathF.Atan2(d.Y / time + 4.9f * time, flat / time), 0, 1.2f));
}
