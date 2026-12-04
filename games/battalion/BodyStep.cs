// One AI tick (dt) of a body walking or driving toward its place in the formation, at most vmax m/s. Soldiers walk any way
// and face where they go. Vehicles turn first (about 45° a second) and drive along their hull, reversing at half speed to a
// place close behind them; when they are in place they turn to the formation's heading.
(Vector2 P, float Yaw) BodyStep(UnitType kind, Vector2 p, float yaw, Vector2 slot, float formYaw, float vmax, float dt)
{
    var d = slot - p;
    var dist = d.Length();
    if (kind == UnitType.Inf)
    {
        var step = MathF.Min(dist, vmax * dt);
        var np = dist > 1e-3f ? p + d / dist * step : p;
        var face = step > 0.3f ? MathF.Atan2(d.X, -d.Y) : formYaw;
        return (np, TurnToward(yaw, face, 6 * dt));
    }
    var turn = 0.8f * dt;
    if (dist < 0.5f) return (p, TurnToward(yaw, formYaw, turn));
    var dir = MathF.Atan2(d.X, -d.Y);
    var reverse = MathF.Abs(WrapPi(dir - yaw)) > 2.2f && dist < 25;
    var goal = reverse ? dir + MathF.PI : dir;
    var ny = TurnToward(yaw, goal, turn);
    var off = MathF.Abs(WrapPi(goal - ny));
    var along = off >= MathF.PI / 2 ? 0 : MathF.Cos(off);
    var go = MathF.Min(dist, vmax * dt) * along * (reverse ? 0.5f : 1);
    var facing = new Vector2(MathF.Sin(ny), -MathF.Cos(ny)) * (reverse ? -1 : 1);
    return (p + facing * go, ny);
}
