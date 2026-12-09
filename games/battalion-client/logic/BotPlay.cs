// The playtesting bot. Every frame it decides its controls the way a person would: the driver walks to the IFV, gets in,
// waits for a gunner, drives at the nearest enemy and holds once it can see one within 450 m; the gunner gets in once there
// is a driver and shoots the nearest enemy it can see; the rifleman (and a bot without its vehicle) walks to the front and
// shoots soldiers it can see within 350 m ("lase": marks any enemy it can see within 1.5 km with the rangefinder instead,
// and on the way there ranges the ground ahead every three seconds).
// "pilot", "rider" and "jumper" fly, ride and jump out of the dropship (CraftBot).
// Four times a second it asks which of the nearest enemies it can see.
void BotPlay(Written<long> FrameCount)
{
    if (Args.Bot == "") return;
    float dt = DeltaTime;
    float t = Time;
    BotMemory m = Bot;
    Controls c = Idle();
    PlayerInfo me = Server.Me;
    VehicleInfo v = Server.Vehicle;
    ImmutableArray<RayQuery> looks = ImmutableArray<RayQuery>.Empty;
    if (me.Exists && !me.Down)
    {
        Vector3 eye = Seat == 2 ? Body.Muzzle : Seat == 1 ? Body.Vehicle + Vector3.UnitY * 3 : Seat == 3 ? Body.Craft + Vector3.UnitY * 2 : Seat == 4 || Seat == 5 ? Body.GunMuzzle : Body.Eye;
        if (t - m.LookedAt > 0.25f)
        {
            m = m with { LookedAt = t };
            looks = Server.Enemies.OrderBy(e => Vector3.DistanceSquared(e.Position, eye)).Take(6)
                .Where(e => Vector3.Distance(e.Position, eye) < 1500)
                .Select((e, i) => new RayQuery(FrameCount.Value * 8 + 1 + i, "los", eye, Vector3.Normalize(e.Position - eye), Vector3.Distance(e.Position, eye) + 5, e.Id))
                .ToImmutableArray();
        }
        ImmutableArray<int> seen = BotSight.Visible;
        bool vehOk = v.Exists && !v.Down;
        if (Args.Bot is "pilot" or "rider" or "jumper") (c, m) = CraftBot(Args.Bot, Server, Body, Seat, InCraft, m, t, dt, seen);
        else if (Seat == 0)
        {
            float toVeh = Vector3.Distance(Body.Player, Body.Vehicle);
            bool wantVeh = vehOk && toVeh < 150 && (Args.Bot == "driver" ? v.Driver < 0 : Args.Bot == "gunner" && v.Driver >= 0 && v.Gunner < 0);
            if (wantVeh && toVeh < 6)
            {
                float wait = m.WaitT - dt;
                if (wait <= 0) { c = c with { Mount = true }; wait = 1.5f; }
                m = m with { WaitT = wait };
            }
            else if (wantVeh)
                c = c with { Move = new Vector2(0, 1), Sprint = true, Aim = true, AimYawTo = YawTo(Body.Player, Body.Vehicle), AimPitchTo = 0 };
            else if (!(Args.Bot == "gunner" && vehOk && toVeh < 150))
            {
                (EnemyBody target, float _) = NearestEnemy(Server.Enemies, Body.Player, Args.Bot == "lase" ? 1500 : 350, seen, true, Args.Bot != "lase");
                if (target is not null)
                {
                    float jitter = ChaosRange(-0.005f, 0.005f, FrameCount.Value);
                    c = c with { Aim = true, AimYawTo = YawTo(Body.Eye, target.Position) + jitter, AimPitchTo = PitchTo(Body.Eye, target.Position + Vector3.UnitY * Drop(Vector3.Distance(Body.Eye, target.Position), 800)) + jitter, Zoom = true, Fire = true, Tool = Args.Bot == "lase" ? 2 : 1 };
                }
                else
                {
                    (EnemyBody any, float _) = NearestEnemy(Server.Enemies, Body.Player, 99999, seen, false, false);
                    if (any is not null) c = c with { Move = new Vector2(0, 1), Sprint = true, Aim = true, AimYawTo = YawTo(Body.Player, any.Position), AimPitchTo = 0 };
                    if (any is not null && Args.Bot == "lase") c = c with { AimPitchTo = -0.05f, Tool = 2, Fire = t % 3 < 0.3f }; // on the way: ranges the ground ahead
                }
            }
        }
        else if (Seat == 1)
        {
            Vector3 pos = Body.Vehicle;
            if (v.Gunner >= 0 || t > 40)
            {
                (EnemyBody enemy, float d) = NearestEnemy(Server.Enemies, pos, 99999, seen, false, false);
                Vector3 goal = enemy is not null ? enemy.Position : new Vector3(Server.Width / 2, 0, Server.Depth / 2);
                bool hold = enemy is not null && d < 450 && seen.Contains(enemy.Id);
                if (m.ReverseT > 0)
                {
                    m = m with { ReverseT = m.ReverseT - dt };
                    c = c with { Move = new Vector2(-1, -1) };
                }
                else if (hold) m = m with { StuckT = 0 };
                else
                {
                    float diff = WrapAngle(YawTo(pos, goal) - Body.VehicleYaw);
                    c = c with { Move = new Vector2(-Math.Clamp(diff * 2, -1, 1), MathF.Abs(diff) < 1.2f ? 1 : 0.3f) };
                    float stuck = new Vector2(Body.VehicleVelocity.X, Body.VehicleVelocity.Z).Length() < 1 ? m.StuckT + dt : 0;
                    m = stuck > 3 ? m with { StuckT = 0, ReverseT = 2.5f } : m with { StuckT = stuck };
                }
            }
        }
        else
        {
            (EnemyBody target, float _) = NearestEnemy(Server.Enemies, Body.Muzzle, 1500, seen, true, false);
            if (target is not null)
            {
                Vector3 p = target.Position + new Vector3(ChaosRange(-0.4f, 0.4f, FrameCount.Value, 1), ChaosRange(-0.4f, 0.4f, FrameCount.Value, 2), 0);
                p += Vector3.UnitY * Drop(Vector3.Distance(Body.Muzzle, p), 1100); // aim over: the shell falls on the way
                // in the hull's frame: on a slope the hull tilts, and the turret turns and the gun lifts relative to it
                Quaternion hull = Quaternion.CreateFromYawPitchRoll(Body.VehicleYaw, Body.HullPitch, Body.HullRoll);
                Vector3 d = Vector3.Transform(p - Body.Turret, Quaternion.Inverse(hull));
                c = c with { Aim = true, AimYawTo = MathF.Atan2(-d.X, -d.Z), AimPitchTo = MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()), Zoom = true, Fire = true };
            }
        }
    }
    Bot = m;
    BotControls = c;
    if (looks.Length > 0 || BotQueries.Length > 0) BotQueries = looks;
}
