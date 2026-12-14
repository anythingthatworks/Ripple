// One AI tick (dt) of a body walking or driving toward its place, at most vmax m/s.
//  On the way around a building, slot is the corner it makes for and left how far it has to go in all (NextWay), so it does not slow down there.
//  Soldiers walk any way, faster the further behind they are, and face where they go.
//  Vehicles run on tracks: they only ever move along their hull. Their speed (was: where they were a tick ago) builds and
//  falls at a tank's pace; they bend their way while driving, slower the tighter the turn, and to face well away from where
//  they point they stop and pivot on the spot. A place close behind is backed into. In place, they pivot to the
//  formation's heading.
(Vector2 P, float Yaw) BodyStep(UnitType kind, Vector2 was, Vector2 p, float yaw, Vector2 slot, float formYaw, float vmax, float dt, float left)
{
    Vector2 d = slot - p;
    float dist = d.Length();
    if (kind == UnitType.Inf)
    {
        float step = MathF.Min(dist, MathF.Min(vmax, 2.5f + MathF.Max(0, left - 2)) * dt);
        Vector2 np = dist > 1e-3f ? p + d / dist * step : p;
        float face = step > 0.3f ? MathF.Atan2(d.X, -d.Y) : formYaw;
        return (np, TurnToward(yaw, face, 6 * dt));
    }
    const float Pull = 5, Brake = 9, Pivot = 0.65f; // m/s², m/s², rad/s
    Vector2 Along(float a) => new Vector2(MathF.Sin(a), -MathF.Cos(a));
    float v = Vector2.Dot(p - was, Along(yaw)) / dt; // along the hull, negative backing up
    float want = 0, ny = yaw;
    if (left < 1.5f)
    {
        if (MathF.Abs(v) < 1) ny = TurnToward(yaw, formYaw, Pivot * dt);
    }
    else
    {
        float dir = MathF.Atan2(d.X, -d.Y);
        bool back = MathF.Abs(WrapPi(dir - yaw)) > 2.2f && dist < 25;
        float goal = back ? dir + MathF.PI : dir;
        ny = TurnToward(yaw, goal, Pivot / (1 + MathF.Abs(v) / 15) * dt);
        float off = MathF.Abs(WrapPi(goal - ny));
        float bend = off > 1 ? 0 : MathF.Cos(off) * (1 - 0.5f * off);
        want = MathF.Min(MathF.Min(vmax, back ? 4 : vmax), MathF.Min(MathF.Sqrt(2 * Pull * left), left / dt)) * bend * (back ? -1 : 1);
    }
    float change = want - v;
    float most = (want * v < 0 || MathF.Abs(want) < MathF.Abs(v) ? Brake : Pull) * dt;
    v += Math.Clamp(change, -most, most);
    return (p + Along(yaw + WrapPi(ny - yaw) / 2) * v * dt, ny);
}
