// The dropship bots ("highpilot": a pilot that flies too high, below). "pilot" walks to the dropship, climbs in, goes to the cockpit and, once it has been aboard 12 s (time
// for others to board), climbs to about 50 m and heads for the battlefield's middle, then circles it 600 m out. "rider"
// climbs in, walks around the bay for 8 s, then takes the left door gun and shoots the nearest enemy it can see (or sprays
// the ground below now and then). "chin" climbs in and takes the chin gun: the nearest enemy it sees gets the guns, a rocket now and then. "jumper" climbs in, rides for 20 s, then steps out of the right door. m.StuckT counts the
// time aboard.
(Controls, BotMemory) CraftBot(string role, ServerView s, BodyReport b, int seat, bool aboard, BotMemory m, float t, float dt, ImmutableArray<int> seen)
{
    Controls c = Idle();
    if (seat == 0)
    {
        float d = Vector3.Distance(b.Player, b.Craft);
        if (d < 9)
        {
            float wait = m.WaitT - dt;
            if (wait <= 0) { c = c with { Mount = true }; wait = 1.5f; }
            m = m with { WaitT = wait };
        }
        else c = c with { Move = new Vector2(0, 1), Sprint = true, Aim = true, AimYawTo = YawTo(b.Player, b.Craft), AimPitchTo = 0 };
        return (c, m with { StuckT = 0 });
    }
    if (!aboard) return (c, m);
    if (role == "leaver" && seat is 6 or 7 && m.StuckT > 30) return (c, m with { StuckT = m.StuckT + dt }); // "leaver" flew off and stood up: it stays in the bay, the gunship flying on alone
    if (role is "pilot" or "highpilot" or "flakpilot" && seat is 4 or 5 or 7) return (c with { Mount = t % 2 < 0.2f }, m); // respawned on a gun or bench: up, to the cockpit
    m = m with { StuckT = m.StuckT + dt };
    if (seat == 6)
    {
        Vector3[] round = [new(-1.2f, 0.6f, 3.2f), new(1.2f, 0.6f, -2.0f), new(1.2f, 0.6f, 3.2f), new(-1.2f, 0.6f, -2.0f)];
        bool settle = role is "pilot" or "highpilot" or "flakpilot" or "leaver" or "lockpilot" or "chin" || (role == "rider" && m.StuckT >= 8);
        Vector3 goal = role is "pilot" or "highpilot" or "flakpilot" or "leaver" or "lockpilot" ? StationSpot(3) : role == "chin" ? StationSpot(8) : role == "jumper" ? (m.StuckT > 20 ? new Vector3(4, 0.6f, 0) : new Vector3(0.5f, 0.6f, 0)) : settle ? StationSpot(4) : round[(int)(m.StuckT / 2) % 4];
        Vector3 to = goal - b.Aboard;
        float d = new Vector2(to.X, to.Z).Length();
        if (d < 0.8f && settle)
        {
            float wait = m.WaitT - dt;
            if (wait <= 0) { c = c with { Mount = true }; wait = 1.5f; }
            m = m with { WaitT = wait };
        }
        else c = c with { Move = new Vector2(0, d < 0.4f ? 0 : 1), Aim = true, AimYawTo = YawTo(b.Aboard, goal), AimPitchTo = 0 };
    }
    else if (seat == 3 && role == "lockpilot" && m.StuckT > 6)
    {
        // "lockpilot" (a test): up to 30 m where it is, then it hovers with its nose on the first lased spot, firing now and then
        Lase l = s.Lases.Where(x => x.Client == -9).FirstOrDefault() ?? s.Lases.FirstOrDefault();
        float lift = b.CraftAgl < 25 ? 1 : b.CraftAgl > 35 ? -0.6f : 0;
        c = c with { Lift = lift, Aim = true, AimYawTo = l is not null ? YawTo(b.Craft, l.Point) : b.CraftYaw, AimPitchTo = l is not null && b.CraftAgl > 20 ? PitchTo(b.Craft, l.Point) : 0, Fire = l is not null && b.CraftAgl > 20 && t % 4 < 0.5f };
    }
    else if (seat == 3 && m.StuckT > 12)
    {
        Vector3 middle = new Vector3(s.Width / 2, 0, s.Depth / 2);
        Vector3 flat = new Vector3(b.Craft.X, 0, b.Craft.Z);
        float r = Vector3.Distance(flat, middle);
        float yaw = r > 700 ? YawTo(flat, middle) : YawTo(middle, flat) + MathF.PI / 2 - Math.Clamp((r - 600) / 200, -0.5f, 0.5f);
        // "highpilot" flies too high (220 m, for the missile site), pops flares when a missile comes, and fires the chin guns and rockets now and then
        bool high = role == "highpilot";
        float want = high ? 220 : 50;
        float lift = b.CraftAgl < want - 10 ? 1 : b.CraftAgl > want + 10 ? -0.6f : 0;
        c = c with { Move = new Vector2(0, b.CraftAgl < 25 ? 0 : 1), Lift = lift, Aim = true, AimYawTo = yaw };
        // "flakpilot" flies at the nearest flak gun, low, and fires its chin guns and rockets at it once it is near
        EnemyBody aa = role == "flakpilot" ? s.Enemies.Where(e => e.Kind == "Art").OrderBy(e => Vector3.Distance(e.Position, b.Craft)).FirstOrDefault() : null;
        if (aa is not null)
        {
            float off = MathF.Abs(WrapAngle(YawTo(b.Craft, aa.Position) - b.CraftYaw)), away = Vector3.Distance(aa.Position, b.Craft);
            c = c with { AimYawTo = YawTo(b.Craft, aa.Position), AimPitchTo = away < 900 ? PitchTo(b.Craft + new Vector3(0, 10, 0), aa.Position) : 0, Fire = off < 0.15f && away < 500, Zoom = off < 0.1f && away < 450 && t % 1 < 0.3f };
        }
        if (role == "leaver" && m.StuckT > 30) c = c with { Mount = t % 2 < 0.2f }; // then it leaves the seat in flight
        if (high) c = c with { Flare = s.Craft.Lock == 2, Fire = t % 6 < 1, Zoom = t % 15 < 0.5f };
        // it looks down at a mate's lased spot ahead, if there is one (its guns snap to it), else a little down
        Lase ahead = high ? s.Lases.Where(l => MathF.Abs(WrapAngle(YawTo(b.Craft, l.Point) - b.CraftYaw)) < 0.5f).FirstOrDefault() : null;
        if (high) c = c with { AimPitchTo = ahead is not null ? PitchTo(b.Craft + new Vector3(0, 10, 0), ahead.Point) : -0.35f };
    }
    else if (seat == 4 || seat == 5)
    {
        (EnemyBody target, float _) = NearestEnemy(s.Enemies, b.GunMuzzle, 1200, seen, true, false);
        if (target is not null)
        {
            Quaternion hull = Quaternion.CreateFromYawPitchRoll(b.CraftYaw, b.CraftPitch, b.CraftRoll);
            Vector3 d = Vector3.Transform(target.Position - b.GunMuzzle, Quaternion.Inverse(hull));
            float outward = seat == 4 ? MathF.PI / 2 : -MathF.PI / 2;
            c = c with { Aim = true, AimYawTo = WrapAngle(MathF.Atan2(-d.X, -d.Z) - outward), AimPitchTo = MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()), Zoom = true, Fire = true };
        }
        else c = c with { Aim = true, AimYawTo = 0.3f * MathF.Sin(t * 0.5f), AimPitchTo = -0.5f, Fire = t % 4 < 0.4f };
    }
    else if (seat == 8)
    {
        (EnemyBody target, float _) = NearestEnemy(s.Enemies, b.GunMuzzle, 1500, seen, true, false);
        if (target is not null)
        {
            Quaternion hull = Quaternion.CreateFromYawPitchRoll(b.CraftYaw, b.CraftPitch, b.CraftRoll);
            Vector3 d = Vector3.Transform(target.Position - b.GunMuzzle, Quaternion.Inverse(hull));
            c = c with { Aim = true, AimYawTo = MathF.Atan2(-d.X, -d.Z), AimPitchTo = MathF.Atan2(d.Y, new Vector2(d.X, d.Z).Length()), Fire = t % 2 < 1.2f, Zoom = t % 8 < 0.3f };
        }
        else c = c with { Aim = true, AimYawTo = 1.2f * MathF.Sin(t * 0.4f), AimPitchTo = -0.6f };
    }
    return (c, m);
}
