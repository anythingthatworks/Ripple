// Every frame (then the hands, below): looking and aiming (not while the hologram map is out), zoom, stance, the crosshair's drift, the body's wished velocity on
// foot (or aboard; crawling when downed or prone, slower crouched, slow dragging a man, pulled along when dragged), the IFV's speed and heading when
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
        if ((seat == 0 || seat is 6 or 7) && !HoloOut)
        {
            float turn1 = Sens * (Server.Me.Kit == "sniper" && Tool == 1 ? 1 - 0.87f * Zoom : 1); // through the scope the mouse moves the view as much on the screen
            LookYaw = c.Aim ? c.AimYawTo : LookYaw - c.Look.X * turn1;
            LookPitch = Math.Clamp(c.Aim ? c.AimPitchTo : LookPitch - c.Look.Y * turn1, -1.45f, 1.45f);
            if (MagCheck)
            {
                if (CheckPitch < -5) CheckPitch = LookPitch; // where he was looking, to go back to
                LookPitch += ((Downed ? -0.5f : -1.2f) - LookPitch) * MathF.Min(1, dt * 10); // looking at the magazine and the rig: the view stays down there (lying downed, only a little down: the rig is before him)
            }
            else if (CheckPitch > -5)
            {
                // R let go: the view goes back up to where it was (moving the mouse meanwhile moves that too)
                float back = Math.Clamp(CheckPitch - c.Look.Y * Sens, -1.45f, 1.45f);
                LookPitch += (back - LookPitch) * MathF.Min(1, dt * 12);
                CheckPitch = MathF.Abs(back - LookPitch) < 0.01f ? -9 : back;
            }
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
        else if (seat == 8)
        {
            // the chin turret: round to the sides and well down under the nose
            GunYaw = Math.Clamp(c.Aim ? c.AimYawTo : GunYaw - c.Look.X * Sens, -1.9f, 1.9f);
            GunPitch = Math.Clamp(c.Aim ? c.AimPitchTo : GunPitch - c.Look.Y * Sens, -1.3f, 0.2f);
        }
        else if (seat == 1) ChaseYaw -= c.Look.X * Sens;
    }
    Zoom += ((c.Zoom ? 1 : 0) - Zoom) * MathF.Min(1, dt * 14);
    // stance (on foot): Ctrl or mouse 5 crouches (again: up); Alt goes prone, and on the move he dives forward into it; Alt again, a jump or
    // sprinting gets him up (not in the middle of a dive)
    float clock = Time;
    bool afoot = seat == 0 && !inCraft && !Downed && !Down;
    if (!afoot) { if (Stance != 0) Stance = 0; }
    else
    {
        Vector2 keys = new(c.Crouch ? 1 : 0, c.Prone ? 1 : 0), had = StanceWas;
        int st = Stance;
        if (keys.X > 0 && had.X == 0) st = st == 1 ? 0 : 1;
        if (keys.Y > 0 && had.Y == 0)
        {
            Vector3 hv = new(Body.PlayerVelocity.X, 0, Body.PlayerVelocity.Z);
            if (st == 2) st = 0;
            else
            {
                if (hv.Length() > 2.5f && Body.OnFloor) { DiveAt = clock; DiveDir = Vector3.Normalize(hv); }
                st = 2;
            }
        }
        if ((c.Jump || (c.Sprint && c.Move != Vector2.Zero)) && st != 0 && clock - DiveAt > 0.6f) st = 0;
        if (keys != had) StanceWas = keys;
        if (st != Stance) Stance = st;
    }
    // the killbox: on foot below the lowest ground (20 m under sea level) or 40 m past the map's edge, he is put back where he would respawn
    // (at the killhouse's door if he fell from there)
    if (seat == 0 && !inCraft && Server.Me.Exists && clock - FallPlace.At > 2
        && (Body.Player.Y < -20 || Body.Player.X < -40 || Body.Player.Z < -40 || Body.Player.X > Server.Width + 40 || Body.Player.Z > Server.Depth + 40))
    {
        bool kh = Server.KillX != 0 && MathF.Abs(Body.Player.X - Server.KillX) < 25 && MathF.Abs(Body.Player.Z - Server.KillZ) < 17;
        FallPlace = kh ? new Place(clock, Server.KillX + 3 + (Server.MyId % 3) * 1.5f, Server.KillZ + 21)
            : new Place(clock, Server.StartX - 18 - 100 + (Server.MyId % 6) * 3, Server.StartZ + 4 + (Server.MyId / 6 % 3) * 3);
        FallNote = new Note("fell off the map: back at the start", clock);
    }
    // the crosshair (not the view) drifts: a slow wander that grows when he moves, runs or is in the air and with firing (Bloom), less crouched
    // or prone and aiming down the sights, with a bounce in step while he moves; shot kicks (Weapons) settle back into it at the gun's rate
    if (seat == 0 && !inCraft && !Down)
    {
        GunFeel f = Feel(Server.Me.Kit);
        float moving = MathF.Min(new Vector2(Body.PlayerVelocity.X, Body.PlayerVelocity.Z).Length() / 5f, 1.8f);
        float hold = Steady(Stance, Downed) * (1 - 0.4f * Zoom);
        float wander = (f.Sway * (1 + 2.5f * moving + (Body.OnFloor ? 0 : 3)) + Bloom) * hold;
        Vector2 drift = new Vector2(MathF.Sin(clock * 0.9f) + 0.5f * MathF.Sin(clock * 2.3f + 1), MathF.Cos(clock * 0.7f + 2) + 0.5f * MathF.Sin(clock * 1.9f)) / 1.5f * wander;
        Vector2 bob = new Vector2(MathF.Sin(clock * 5.5f), MathF.Sin(clock * 11f) * 0.6f) * 0.012f * moving * Steady(Stance, Downed);
        Sway += (drift + bob - Sway) * MathF.Min(1, dt * f.Recover);
        Bloom -= MathF.Min(Bloom, Bloom * MathF.Min(1, dt * f.Recover * 0.35f) + dt * 0.0005f);
    }
    else if (Sway != Vector2.Zero || Bloom != 0) { Sway -= Sway; Bloom -= Bloom; }
    Mate by = DraggedBy;
    if (by is not null && Downed && Seat == 0)
    {
        // dragged: kept a little behind the mate dragging him
        Vector3 off = new Vector3(Body.Player.X - by.Position.X, 0, Body.Player.Z - by.Position.Z);
        Vector3 goal = by.Position + (off.Length() > 0.01f ? Vector3.Normalize(off) : Vector3.UnitZ) * 1.3f;
        Vector3 pull = new Vector3(goal.X - Body.Player.X, 0, goal.Z - Body.Player.Z) * 4;
        PlayerVelocity = pull.Length() > 6 ? Vector3.Normalize(pull) * 6 : pull;
    }
    else if (Walking && Stance == 2 && clock - DiveAt < 0.45f)
        PlayerVelocity = DiveDir * 8.5f * (1 - (clock - DiveAt) / 0.45f * 0.7f); // the dive: thrown forward, slowing as he lands
    else PlayerVelocity = Walking ? Walk(Body.PlayerVelocity, Body.OnFloor, c.Move, c.Sprint && !Downed && Dragging is null && Stance == 0, LookYaw, dt,
        Downed ? 0.15f : Dragging is not null ? 0.45f : Stance == 2 ? 0.25f : Stance == 1 ? 0.55f : 1) : Vector3.Zero; // crawling prone, slower crouched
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
        if (!Overview) PilotPitch = Math.Clamp(c.Aim ? c.AimPitchTo : PilotPitch - c.Look.Y * Sens, -1.25f, 0.2f); // the view up and down: down to steep
        Flight = FlyStep(Flight, Overview ? Vector2.Zero : c.Move, Overview ? 0 : c.Lift, c.Sprint, turn, Body.CraftAgl, dt, PilotPitch);
    }
    else Flight = new CraftFlight(Body.CraftVelocity, Body.CraftYaw, Body.CraftPitch, Body.CraftRoll);

    // the hands: a medic holding E over a downed squad mate gets him up after three seconds. While the hologram map is out the mouse
    // moves its cursor; a click pings the spot under it for everyone (the server places it on the ground: Y -9999), holding the right
    // button draws a line every map shows (a point each 12 m the cursor moves), X wipes this player's lines.
    float t = Time;
    Mate m = Server.Me.Kit == "medic" && Wants.Mount ? NearDowned : null;
    if (m is null)
    {
        if (ReviveStart >= 0) ReviveStart = -1;
    }
    else if (ReviveOf != m.Client || ReviveStart < 0)
    {
        ReviveOf = m.Client;
        ReviveStart = t;
    }
    else if (t - ReviveStart >= 3)
    {
        CareSent = new Sent(t, [new ClientAction("revive", m.Client, Vector3.Zero, Vector3.Zero, 0)]);
        CareNote = new Note($"{m.Name} is up", t);
        ReviveStart = -1;
    }
    if (Args.Bot == "hurt" && Server.Me.Exists && !Downed && !Down && (Server.Me.Health > 99 || Args.UiTest) && t > 8 && t - CareSent.At > 20)
        CareSent = new Sent(t, [new ClientAction("cheatdown", 0, Vector3.Zero, Vector3.Zero, 0)]); // testing: down himself
    // the UI test area: once the server has laid it out (and on every new map) the bots stand there
    if (Args.UiTest && Server.Connected && Server.Me.Exists && UiPlace.At < MathF.Max(SpawnPlace.At, RespawnPlace.At) && Server.UiX != 0) UiPlace = UiSpot(Server, t);
    bool on = HoloOut;
    Vector2 was = HoloWas;
    Vector2 now = new(on && c.Fire ? 1 : 0, on && c.Clear ? 1 : 0);
    if (now != was) HoloWas = now;
    if (!on)
    {
        if (StrokeN > 0) { StrokeId++; StrokeN = 0; }
        return;
    }
    float w = MathF.Max(1, Server.Width), d = MathF.Max(1, Server.Depth);
    // the wheel zooms about the cursor (the ground under it stays put); the mouse moves the cursor, and pushing it off the shown part pans the map
    Vector2 cur = HoloCursor, ctr = HoloCenter;
    float zoom = HoloZoom;
    if (c.Wheel != 0)
    {
        float nz = Math.Clamp(zoom * MathF.Pow(1.3f, c.Wheel), 1, 8);
        ctr = cur + (ctr - cur) * (zoom / nz);
        zoom = nz;
    }
    if (c.Zoom && c.Look != Vector2.Zero)
    {
        // the right button held orbits the map: across turns it, up and down tilts it
        HoloYaw = WrapAngle(HoloYaw + c.Look.X * 0.006f);
        HoloTilt = Math.Clamp(HoloTilt + c.Look.Y * 0.004f, -0.1f, 1.45f); // down to looking across it nearly edge-on
    }
    else if (c.Look != Vector2.Zero)
    {
        // the cursor moves the way the mouse does on the screen, however the map is turned
        float cy = MathF.Cos(HoloYaw), sy = MathF.Sin(HoloYaw);
        Vector2 md = new Vector2(c.Look.X * cy - c.Look.Y * sy, c.Look.X * sy + c.Look.Y * cy);
        cur += new Vector2(md.X * 0.0009f, md.Y * 0.0009f * w / d) / zoom;
    }
    cur = Vector2.Clamp(cur, Vector2.Zero, Vector2.One);
    float half = 0.5f / zoom, edge = half * 0.94f;
    ctr = new Vector2(Math.Clamp(Math.Clamp(ctr.X, cur.X - edge, cur.X + edge), half, 1 - half), Math.Clamp(Math.Clamp(ctr.Y, cur.Y - edge, cur.Y + edge), half, 1 - half));
    cur = Vector2.Clamp(cur, ctr - new Vector2(half), ctr + new Vector2(half));
    if (cur != HoloCursor) HoloCursor = cur;
    if (ctr != HoloCenter) HoloCenter = ctr;
    if (zoom != HoloZoom) HoloZoom = zoom;
    Vector3 at = new(cur.X * w, -9999, cur.Y * d);
    ImmutableArray<ClientAction>.Builder acts = ImmutableArray.CreateBuilder<ClientAction>();
    // the left button: a click pings where the cursor is, held it draws
    if (now.X > 0 && was.X == 0) HoloPressAt = t;
    if (now.X == 0 && was.X > 0 && t - HoloPressAt <= HoloTap) acts.Add(new ClientAction("ping", -1, at, Vector3.Zero, 0));
    if (now.Y > 0 && was.Y == 0) acts.Add(new ClientAction("clear", 0, Vector3.Zero, Vector3.Zero, 0));
    if (now.X > 0 && t - HoloPressAt > HoloTap)
    {
        if (StrokeN == 0 || Vector2.Distance(new Vector2(at.X, at.Z), new Vector2(StrokeLast.X, StrokeLast.Z)) > MathF.Max(2, 8 / zoom)) // finer when zoomed in
        {
            acts.Add(new ClientAction("draw", StrokeId, at, Vector3.Zero, StrokeN));
            StrokeN++;
            StrokeLast = at;
        }
    }
    else if (StrokeN > 0)
    {
        StrokeId++;
        StrokeN = 0;
    }
    if (acts.Count > 0) DrawSent = new Sent(t, acts.ToImmutable());
}
