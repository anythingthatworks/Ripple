// The playtesting bot. Every frame it decides its controls the way a person would: the driver walks to the IFV, gets in,
// waits for a gunner, drives at the nearest enemy and holds once it can see one within 450 m; the gunner gets in once there
// is a driver and shoots the nearest enemy it can see; the rifleman (and a bot without its vehicle) walks to the front and
// shoots soldiers it can see within 350 m (a medic first runs to a downed mate and gets him up; "lase": marks any enemy it can see within 1.5 km with the rangefinder instead,
// and on the way there ranges the ground ahead every three seconds).
// "ui" (the UI test area) stays about its spot facing Red: it pings and lases the soldiers it sees, side-steps now and then, and holds the map out a while,
// zooming and drawing. "drag" drags a downed mate back to the start. "map" holds the hologram map out, pinging and drawing on it. "pilot", "rider", "chin" and "jumper" fly, ride, man the chin gun and jump out of the dropship (CraftBot).
// "killlase" goes into the killhouse like "killhouse" but lases its men for the escort; "checker" fires and holds R to look at the rig.
// "diver" tries the stances: a sprint and a dive prone, firing prone, crouched and standing.
// "scope" stands aiming down its sights at the nearest enemy (with kit "at": its launcher at a flak gun first).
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
        Vector3 eye = Seat == 2 ? Body.Muzzle : Seat == 1 ? Body.Vehicle + Vector3.UnitY * 3 : Seat == 3 ? Body.Craft + Vector3.UnitY * 2 : Seat is 4 or 5 or 8 ? Body.GunMuzzle : Body.Eye;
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
        if (Args.Bot == "map") // the hologram map out: the cursor wanders, it pings now and then and draws
            c = c with { Tool = 4, Look = new Vector2(MathF.Sin(t * 0.7f) * 6, MathF.Cos(t * 0.5f) * 5), Fire = t % 5 < 0.1f || t % 9 is > 4 and < 6, Zoom = t % 7 > 5.5f, Wheel = t % 12 < 1 ? 0.05f : t % 12 is > 6 and < 7 ? -0.05f : 0 };
        else if (Args.Bot is "ui" or "hurt" && Seat == 0 && !(Server.Me.Kit == "medic" && Server.Mates.Any(x => x.Client != Server.MyId && x.Bleed >= 0 && !x.Down)))
        {
            EnemyBody target = Server.Enemies.OrderBy(e => Vector3.DistanceSquared(e.Position, Body.Player)).Skip(Server.MyId % 3).FirstOrDefault();
            float phase = (t + Server.MyId * 2.3f) % 20;
            bool map = phase > 15;
            Vector3 look = target is not null ? target.Position + Vector3.UnitY : Body.Eye + new Vector3(0, 0, -50);
            c = c with
            {
                Tool = map ? 4 : 2, Aim = !map, AimYawTo = YawTo(Body.Player, look), AimPitchTo = PitchTo(Body.Eye, look),
                Move = phase is > 3 and < 5 ? new Vector2(MathF.Sin(t * 0.9f + Server.MyId), 0) : Vector2.Zero,
                Fire = map ? phase % 2 < 0.05f || phase is > 18 and < 19.2f : phase % 4 < 0.1f, Zoom = map ? phase is > 16 and < 17f : phase is > 8 and < 11,
                Look = map ? new Vector2(MathF.Sin(t * 0.7f) * 4, MathF.Cos(t * 0.5f) * 3) : Vector2.Zero, Wheel = map && phase < 15.4f ? 0.1f : map && phase > 19.6f ? -0.1f : 0,
            };
            if (phase is > 11 and < 15) c = c with { Tool = 1, AimPitchTo = phase < 11.8f ? -0.3f : -1.05f, Fire = phase < 11.8f, Zoom = false, Reload = phase is > 12 and < 12.1f or > 13 and < 14.8f }; // a burst, it swaps the magazine (a tap of R), then looks at it (R held)
        }
        else if (Args.Bot == "scope" && Seat == 0) // stands with the zoom held on the nearest enemy, a shot every few seconds
        {
            EnemyBody target = Server.Enemies.OrderBy(e => Server.Me.Kit == "at" && e.Kind == "Art" ? -1 : seen.Contains(e.Id) ? 0 : 1).ThenBy(e => Vector3.DistanceSquared(e.Position, Body.Player)).FirstOrDefault();
            if (target is not null) c = c with { Tool = Server.Me.Kit == "at" ? 3 : 1, Aim = true, AimYawTo = YawTo(Body.Eye, target.Position), AimPitchTo = PitchTo(Body.Eye, target.Position), Zoom = t % 12 > 3, Fire = t % 4 < 0.2f };
        }
        else if (Args.Bot == "edge" && Seat == 0) c = c with { Aim = true, AimYawTo = MathF.PI, AimPitchTo = 0, Move = new Vector2(0, 1), Sprint = true }; // sprints south off the map (the killbox)
        else if (Args.Bot == "checker" && Seat == 0) // looks a little up, fires a burst, then holds R a while to look at the rig, again and again
        {
            float s = t % 6;
            c = c with { Tool = 1, Look = s < 0.2f ? new Vector2(0, -20) : Vector2.Zero, Fire = s > 1 && s < 2, Reload = s > 3 && s < 4.5f };
        }
        else if ((Args.Bot == "killhouse" || Args.Bot == "killlase") && Seat == 0 && Server.KillX != 0)
        {
            // to the killhouse's south door, in, and on into the south-east room, firing at the men it sees
            Vector3 k = new Vector3(Server.KillX, 0, Server.KillZ);
            float dx = Body.Player.X - k.X, dz = Body.Player.Z - k.Z;
            bool outside = MathF.Abs(dx) > 24.5f || MathF.Abs(dz) > 16.5f;
            // round the house to the south (main) door, then in
            Vector3 goal = !outside ? k + new Vector3(-3, 0, 8)
                : dz < 16.5f && (MathF.Abs(dx) > 24 || dz < -16) ? k + new Vector3(dx < 3 ? -28 : 28, 0, 21) // beside or behind the house: to its corner first
                : dz < 24 && MathF.Abs(dx - 3) < 2.5f ? k + new Vector3(3, 0, 10) : k + new Vector3(3, 0, 23);
            Vector3 flat = Body.Player with { Y = 0 };
            Vector3 craft = Body.Craft with { Y = 0 };
            if (Server.Craft.Exists && Vector3.Distance(flat, craft) < 16 && MathF.Abs(flat.Z - craft.Z) < 12) goal = craft + new Vector3(0, 0, 20); // round the parked gunship, not into it
            (EnemyBody target, float _) = NearestEnemy(Server.Enemies, Body.Player, 45, seen, true, true);
            if (target is not null && (outside || MathF.Abs(target.Position.X - k.X) > 24 || MathF.Abs(target.Position.Z - k.Z) > 16)) target = null; // only the killhouse's own men, once in
            if (target is not null)
                c = c with { Aim = true, AimYawTo = YawTo(Body.Eye, target.Position), AimPitchTo = PitchTo(Body.Eye, target.Position), Fire = Args.Bot == "killhouse", Tool = Args.Bot == "killhouse" ? 1 : 2, Zoom = Args.Bot == "killlase" }; // killlase: lases them for the escort
            else c = c with { Move = new Vector2(0, Vector3.Distance(flat, goal) > 0.8f ? 1 : 0), Aim = true, AimYawTo = YawTo(Body.Player, goal), AimPitchTo = 0, Tool = 1 };
        }
        else if (Args.Bot == "drag" && Seat == 0) // goes to a downed mate, takes hold of him (G) and drags him back to the start
        {
            Mate held = Dragging;
            Mate hurt = Server.Mates.Where(x => x.Client != Server.MyId && x.Bleed >= 0 && !x.Down && x.Seat == 0).OrderBy(x => Vector3.Distance(x.Position, Body.Player)).FirstOrDefault();
            // to the gunship when there is one (E there takes him aboard: medevac), else to the start
            bool ship = Server.Craft.Exists && !Server.Craft.Lost;
            Vector3 home = ship ? Body.Craft : new(Server.StartX, 0, Server.StartZ);
            if (held is not null) c = c with { Move = new Vector2(0, 1), Aim = true, AimYawTo = YawTo(Body.Player, home), AimPitchTo = 0, Mount = ship && Vector3.Distance(Body.Player, Body.Craft) < 9 && t % 1 < 0.5f };
            else if (hurt is not null)
            {
                float dh = Vector3.Distance(hurt.Position, Body.Player);
                c = c with { Move = new Vector2(0, dh > 1.5f ? 1 : 0), Aim = true, AimYawTo = YawTo(Body.Player, hurt.Position), AimPitchTo = 0, Drag = dh < 2.5f };
            }
        }
        else if (Args.Bot == "diver" && Seat == 0) // tries the stances, over and over: sprints and dives prone, fires lying down, crouches and fires, stands and fires
        {
            float s = t % 24;
            c = c with
            {
                Aim = true, AimYawTo = LookYaw, AimPitchTo = 0.05f, Tool = 1, Move = new Vector2(0, s > 4 && s < 7 ? 1 : 0), Sprint = s > 4 && s < 6.5f, Prone = s > 6.4f && s < 6.6f,
                Crouch = (s > 13 && s < 13.2f) || (s > 18 && s < 18.2f), Fire = (s > 9 && s < 11) || (s > 15 && s < 17) || (s > 20 && s < 22),
            };
        }
        else if (Args.Bot is "pilot" or "highpilot" or "flakpilot" or "leaver" or "lockpilot" or "rider" or "chin" or "jumper") (c, m) = CraftBot(Args.Bot, Server, Body, Seat, InCraft, m, t, dt, seen);
        else if (Seat == 0)
        {
            float toVeh = Vector3.Distance(Body.Player, Body.Vehicle);
            bool wantVeh = vehOk && toVeh < 150 && (Args.Bot == "driver" ? v.Driver < 0 : Args.Bot == "gunner" && v.Driver >= 0 && v.Gunner < 0);
            // a medic goes to the nearest downed mate (within 400 m) and holds E over him
            Mate hurt = Server.Me.Kit == "medic" && !Downed ? Server.Mates.Where(x => x.Client != Server.MyId && x.Bleed >= 0 && !x.Down && x.Seat == 0 && Vector3.Distance(x.Position, Body.Player) < 400)
                .OrderBy(x => Vector3.Distance(x.Position, Body.Player)).FirstOrDefault() : null;
            if (hurt is not null)
            {
                float dh = Vector3.Distance(hurt.Position, Body.Player);
                c = c with { Move = new Vector2(0, dh > 1.5f ? 1 : 0), Sprint = dh > 6, Aim = true, AimYawTo = YawTo(Body.Player, hurt.Position), AimPitchTo = 0, Mount = dh < 2.6f };
            }
            else if (wantVeh && toVeh < 6)
            {
                float wait = m.WaitT - dt;
                if (wait <= 0) { c = c with { Mount = true }; wait = 1.5f; }
                m = m with { WaitT = wait };
            }
            else if (wantVeh)
                c = c with { Move = new Vector2(0, 1), Sprint = true, Aim = true, AimYawTo = YawTo(Body.Player, Body.Vehicle), AimPitchTo = 0 };
            else if (!(Args.Bot == "gunner" && vehOk && toVeh < 150))
            {
                // the anti-tank man fires his launcher at armour he can see within 500 m
                EnemyBody armour = Server.Me.Kit == "at" && AtRockets > 0 ? Server.Enemies.Where(e => e.Kind != "Inf" && seen.Contains(e.Id) && Vector3.Distance(e.Position, Body.Eye) < 500)
                    .OrderBy(e => Vector3.Distance(e.Position, Body.Eye)).FirstOrDefault() : null;
                (EnemyBody target, float _) = NearestEnemy(Server.Enemies, Body.Player, Args.Bot == "lase" ? 1500 : 350, seen, true, Args.Bot != "lase");
                if (armour is not null)
                    c = c with { Aim = true, AimYawTo = YawTo(Body.Eye, armour.Position), AimPitchTo = PitchTo(Body.Eye, armour.Position), Tool = 3, Fire = Tool == 3 };
                else if (target is not null)
                {
                    float jitter = ChaosRange(-0.005f, 0.005f, FrameCount.Value);
                    c = c with { Aim = true, AimYawTo = YawTo(Body.Eye, target.Position) + jitter, AimPitchTo = PitchTo(Body.Eye, target.Position) + jitter, Zoom = true, Fire = true, Tool = Args.Bot == "lase" ? 2 : 1 };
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
                // bolts fly straight: aim right at it
                // in the hull's frame: on a slope the hull tilts, and the turret turns and the gun lifts relative to it
                Quaternion hull = Quaternion.CreateFromYawPitchRoll(Body.VehicleYaw, Body.HullPitch, Body.HullRoll);
                Vector3 d = Vector3.Transform(p - Body.Turret, Quaternion.Inverse(hull));
                c = c with { Aim = true, AimYawTo = MathF.Atan2(-d.X, -d.Z), AimPitchTo = MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()), Zoom = true, Fire = true };
            }
        }
    }
    if (Downed) c = c with { Move = Vector2.Zero, Sprint = false }; // downed, it lies still and fights
    // out of rounds: hold R until a fresh magazine is in
    if (Seat == 0 && MagIn == 0 && Mags.Length > 0 && (Tool == 1 || Downed) && ReloadStart < 0) c = c with { Reload = !ReloadWas, Fire = false }; // a tap of R
    Bot = m;
    BotControls = c;
    if (looks.Length > 0 || BotQueries.Length > 0) BotQueries = looks;
}
