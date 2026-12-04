// The playtesting bot. Every frame it decides its controls the way a person would: the driver walks to the IFV, gets in,
// waits for a gunner, drives at the nearest enemy and holds once it can see one within 450 m; the gunner gets in once there
// is a driver and shoots the nearest enemy it can see; the rifleman (and a bot without its vehicle) walks to the front and
// shoots soldiers it can see within 350 m. Four times a second it asks which of the nearest enemies it can see.
void BotPlay(Written<long> FrameCount)
{
    if (Args.Bot == "") return;
    var dt = DeltaTime;
    var t = Time;
    var m = Bot;
    var c = Idle();
    var me = Server.Me;
    var v = Server.Vehicle;
    var looks = ImmutableArray<RayQuery>.Empty;
    if (me.Exists && !me.Down)
    {
        var eye = Seat == 2 ? Body.Muzzle : Seat == 1 ? Body.Vehicle + Vector3.UnitY * 3 : Body.Eye;
        if (t - m.LookedAt > 0.25f)
        {
            m = m with { LookedAt = t };
            looks = Server.Enemies.OrderBy(e => Vector3.DistanceSquared(e.Position, eye)).Take(6)
                .Where(e => Vector3.Distance(e.Position, eye) < 1500)
                .Select((e, i) => new RayQuery(FrameCount.Value * 8 + 1 + i, "los", eye, Vector3.Normalize(e.Position - eye), Vector3.Distance(e.Position, eye) + 5, e.Id))
                .ToImmutableArray();
        }
        var seen = BotSight.Visible;
        var vehOk = v.Exists && !v.Down;
        if (Seat == 0)
        {
            var toVeh = Vector3.Distance(Body.Player, Body.Vehicle);
            var wantVeh = vehOk && toVeh < 150 && (Args.Bot == "driver" ? v.Driver < 0 : Args.Bot == "gunner" && v.Driver >= 0 && v.Gunner < 0);
            if (wantVeh && toVeh < 6)
            {
                var wait = m.WaitT - dt;
                if (wait <= 0) { c = c with { Mount = true }; wait = 1.5f; }
                m = m with { WaitT = wait };
            }
            else if (wantVeh)
                c = c with { Move = new Vector2(0, 1), Sprint = true, Aim = true, AimYawTo = YawTo(Body.Player, Body.Vehicle), AimPitchTo = 0 };
            else if (!(Args.Bot == "gunner" && vehOk && toVeh < 150))
            {
                var (target, _) = NearestEnemy(Server.Enemies, Body.Player, 350, seen, true, true);
                if (target is not null)
                {
                    var jitter = ChaosRange(-0.005f, 0.005f, FrameCount.Value);
                    c = c with { Aim = true, AimYawTo = YawTo(Body.Eye, target.Position) + jitter, AimPitchTo = PitchTo(Body.Eye, target.Position + Vector3.UnitY * Drop(Vector3.Distance(Body.Eye, target.Position), 800)) + jitter, Zoom = true, Fire = true };
                }
                else
                {
                    var (any, _) = NearestEnemy(Server.Enemies, Body.Player, 99999, seen, false, false);
                    if (any is not null) c = c with { Move = new Vector2(0, 1), Sprint = true, Aim = true, AimYawTo = YawTo(Body.Player, any.Position), AimPitchTo = 0 };
                }
            }
        }
        else if (Seat == 1)
        {
            var pos = Body.Vehicle;
            if (v.Gunner >= 0 || t > 40)
            {
                var (enemy, d) = NearestEnemy(Server.Enemies, pos, 99999, seen, false, false);
                var goal = enemy is not null ? enemy.Position : new Vector3(Server.Width / 2, 0, Server.Depth / 2);
                var hold = enemy is not null && d < 450 && seen.Contains(enemy.Id);
                if (m.ReverseT > 0)
                {
                    m = m with { ReverseT = m.ReverseT - dt };
                    c = c with { Move = new Vector2(-1, -1) };
                }
                else if (hold) m = m with { StuckT = 0 };
                else
                {
                    var diff = WrapAngle(YawTo(pos, goal) - Body.VehicleYaw);
                    c = c with { Move = new Vector2(-Math.Clamp(diff * 2, -1, 1), MathF.Abs(diff) < 1.2f ? 1 : 0.3f) };
                    var stuck = new Vector2(Body.VehicleVelocity.X, Body.VehicleVelocity.Z).Length() < 1 ? m.StuckT + dt : 0;
                    m = stuck > 3 ? m with { StuckT = 0, ReverseT = 2.5f } : m with { StuckT = stuck };
                }
            }
        }
        else
        {
            var (target, _) = NearestEnemy(Server.Enemies, Body.Muzzle, 1500, seen, true, false);
            if (target is not null)
            {
                var p = target.Position + new Vector3(ChaosRange(-0.4f, 0.4f, FrameCount.Value, 1), ChaosRange(-0.4f, 0.4f, FrameCount.Value, 2), 0);
                p += Vector3.UnitY * Drop(Vector3.Distance(Body.Muzzle, p), 1100); // aim over: the shell falls on the way
                // in the hull's frame: on a slope the hull tilts, and the turret turns and the gun lifts relative to it
                var hull = Quaternion.CreateFromYawPitchRoll(Body.VehicleYaw, Body.HullPitch, Body.HullRoll);
                var d = Vector3.Transform(p - Body.Turret, Quaternion.Inverse(hull));
                c = c with { Aim = true, AimYawTo = MathF.Atan2(-d.X, -d.Z), AimPitchTo = MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()), Zoom = true, Fire = true };
            }
        }
    }
    Bot = m;
    BotControls = c;
    if (looks.Length > 0 || BotQueries.Length > 0) BotQueries = looks;
}
