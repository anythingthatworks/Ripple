// Every frame: a pulled trigger fires when the weapon is ready (rifle 0.13 s, machine gun 0.075 s with a scatter, the anti-tank launcher 2.5 s
// (four rockets, more at the gunship or the start), downed: the rifle only, door gun 0.08 s, cannon 0.35 s, the gunship's chin guns 0.06 s and
// rockets 0.4 s), and every round in flight moves on. Rounds are bolts that fly straight; the host casts each one's step as a ray (from where it was to
// where it is now) against the ground, buildings and the enemies' hit boxes; when the answer says it hit an enemy body the hit goes to the server (a rifle
// does nothing to armour; the cannon and chin guns also hit soldiers within 4 m, a rocket within 10 m).
// The pilot (seat 3): the left button fires the chin guns, the right button a rocket, F a flare. Chin bolts carry the gunship's own speed and scatter;
// rockets fly straight. Pointed (within 6 degrees, with a clear line) at a spot a squad mate is lasing (Snap), the chin guns aim right onto it, allowing
// for the gunship's speed, and rockets steer to it. What is fired comes off the gunship's stores on the server.
// The designator (key 2): a click pings where it points (every player sees it), holding the right button lases: four times a second the host casts the
// beam (ground, buildings, trees and enemy bodies, out to 4 km), the range shows in the middle of the screen, and the spot goes to the server, which
// shows it to everyone and to the pilot as a target while it is held.
void Weapons(Written<float> Time)
{
    float t = Time.Value;
    float dt = DeltaTime;
    Controls c = Wants;
    bool designator = c.Fire || c.Zoom ? Tool == 2 && Walking && !Overview && !Down && !Downed : false;
    string kit = Server.Me.Kit;

    // the designator: last frame's beam, then this frame's
    if (LaserPending != 0)
    {
        RayHit beam = Rays.FirstOrDefault(a => a.Query.Id == LaserPending);
        if (beam is not null)
        {
            LaserPending = 0;
            if (beam.Distance < beam.Query.Range - 0.01f)
            {
                Vector3 end = beam.Query.From + beam.Query.Dir * beam.Distance;
                bool ping = beam.Query.Kind == "ping";
                LaserSent = new Sent(t, [new ClientAction(ping ? "ping" : "laser", beam.Body, end, beam.Query.Dir, beam.Distance)]);
            }
        }
        else if (t > NextLaserAt + 1) LaserPending = 0; // the host never answered (the view changed): try again
    }
    bool click = c.Fire && !FireWas;
    FireWas = c.Fire;
    if (designator && LaserPending == 0 && ((c.Zoom && t >= NextLaserAt) || (click && !c.Zoom)))
    {
        long id = FrameCount * 64 + 63;
        // from the designator in the hands, toward what the crosshair is on (so its beam shows)
        Vector3 lf = HandAt(Body.Eye, AimDir, 0.14f, 0.18f, 0.5f);
        LaserQueries = [new RayQuery(id, c.Zoom ? "laser" : "ping", lf, Vector3.Normalize(Body.Eye + AimDir * AimDist - lf), 4000, -1)];
        LaserPending = id;
        NextLaserAt = t + 0.25f;
    }
    else if (LaserQueries.Length > 0) LaserQueries = ImmutableArray<RayQuery>.Empty;

    // the pilot's guns: the nose, and a lased spot to snap to (seen clearly last frame)
    CraftInfo k = Server.Craft;
    bool pilot = Seat == 3 && !Overview && !Down && k.Exists && !k.Lost;
    bool chinner = Seat == 8 && !Overview && !Down && k.Exists && !k.Lost; // the chin gunner aims the chin gun and the rockets
    bool guns = chinner || (pilot && k.ChinGunner < 0); // with nobody on the chin gun it points ahead for the pilot
    Vector3 nose = Body.Craft + new Vector3(MathF.Sin(-Body.CraftYaw), 0, -MathF.Cos(-Body.CraftYaw)) * 6 + new Vector3(0, 0.8f, 0);
    // straight off the nose, with the gunship's pitch: where its guns and rockets go (the crosshair shows it), unless they snap to a lased spot
    Vector3 noseDir = Vector3.Normalize(new Vector3(MathF.Sin(-Body.CraftYaw), 0, -MathF.Cos(-Body.CraftYaw)) * MathF.Cos(Body.CraftPitch) + Vector3.UnitY * MathF.Sin(Body.CraftPitch));
    Lase snap = null;
    if (pilot)
    {
        Lase best = Server.Lases.Where(l => l.Client != Server.MyId && Vector3.Distance(l.Point, nose) < 3500)
            .OrderBy(l => Vector3.Dot(Vector3.Normalize(l.Point - nose), noseDir)).LastOrDefault();
        if (best is not null && Vector3.Dot(Vector3.Normalize(best.Point - nose), noseDir) > MathF.Cos(8 * MathF.PI / 180))
        {
            RayHit seen = Rays.FirstOrDefault(a => a.Query.Kind == "los" && a.Query.Target == best.Client);
            // the sight line starts 10 m out, clear of the gunship's own hull
            Vector3 toward = Vector3.Normalize(best.Point - nose);
            if (seen is not null && seen.Distance >= Vector3.Distance(nose, best.Point) - 16) snap = best;
            SnapQueries = [new RayQuery(FrameCount * 64 + 62, "los", nose + toward * 10, toward, Vector3.Distance(nose, best.Point) - 8, best.Client)];
        }
        else if (SnapQueries.Length > 0) SnapQueries = ImmutableArray<RayQuery>.Empty;
    }
    else if (SnapQueries.Length > 0) SnapQueries = ImmutableArray<RayQuery>.Empty;
    if (snap != SnapTo) SnapTo = snap;
    // what the server has not taken off the stores yet
    if (k.Chin != StoresSeen.X || k.Rockets != StoresSeen.Y) { StoresSeen = new Vector2(k.Chin, k.Rockets); ChinSince = 0; RocketsSince = 0; }
    ImmutableArray<ClientAction>.Builder spend = ImmutableArray.CreateBuilder<ClientAction>();

    bool door = Seat == 4 || Seat == 5; // the dropship's door guns: heavy rifle rounds, fast
    ImmutableArray<Round>.Builder flying = MyRounds.ToBuilder();
    bool hands = Walking && !HoloOut && (Tool == 1 || Downed);
    // the magazines: filled for the kit at each life; R tapped swaps the one in the gun for the fullest in the rig, held takes it out to look at
    // (MagCheck: the view goes down to the rig and the magazine, its rounds showing beside it) until let go
    int cap = MagCap(kit);
    if (Down || !Server.Me.Exists) { if (MagKit != "") MagKit = ""; }
    else if (MagKit != kit)
    {
        MagKit = kit;
        MagIn = cap;
        Mags = [.. Enumerable.Repeat(cap, MagCount(kit))];
        ReloadStart = -1;
    }
    if (c.Reload && ReloadPressAt < 0 && !ReloadWas) ReloadPressAt = t;
    if (c.Reload && ReloadPressAt >= 0 && t - ReloadPressAt > 0.3f && hands && ReloadStart < 0 && !MagCheck) MagCheck = true;
    if (!c.Reload && ReloadPressAt >= 0)
    {
        if (!MagCheck && hands && ReloadStart < 0)
        {
            if (Mags.Length == 0) ShotNote = new Note("no magazines left: more at the gunship or the start", t);
            else ReloadStart = t;
        }
        ReloadPressAt = -1;
    }
    if (MagCheck && (!c.Reload || !hands)) MagCheck = false;
    ReloadWas = c.Reload;
    if (ReloadStart >= 0 && !hands) ReloadStart = -1; // put away: the swap stops
    if (ReloadStart >= 0 && t - ReloadStart >= ReloadTime(kit))
    {
        // the fullest from the rig goes in; the one taken out goes back in its pouch, unless it is empty
        int best = 0;
        for (int i = 1; i < Mags.Length; i++) if (Mags[i] > Mags[best]) best = i;
        int fresh = Mags[best];
        Mags = (MagIn > 0 ? Mags.SetItem(best, MagIn) : Mags.RemoveAt(best)).Sort(); // sorted: started ones to the left, full ones to the right
        MagIn = fresh;
        ReloadStart = -1;
    }
    bool reloading = ReloadStart >= 0 || MagCheck;
    bool launcher = Walking && !Downed && Tool == 3 && kit == "at";
    if (click && hands && Seat != 2 && !door && MagIn == 0 && !reloading && !Overview && !Down) ShotNote = new Note("click", t); // dry
    if (c.Fire && !Overview && !Down && (Seat == 2 || door || (hands && MagIn > 0 && !reloading)) && t >= NextFireAt)
    {
        // the rifle, or the machine gunner's machine gun: faster, and it scatters
        bool cannon = Seat == 2;
        bool mg = hands && kit == "mg";
        NextFireAt = t + (cannon ? 0.35f : door ? 0.08f : mg ? 0.075f : kit == "shield" ? 0.2f : kit == "sniper" ? 1.4f : 0.13f); // the shield bearer's pistol: slower; the sniper works his bolt
        ShotsFired++;
        if (!cannon && !door) MagIn--;
        // the rifle fires from its muzzle, at what the crosshair is on (where the gun points: Sway; its tracer shows), and kicks the crosshair:
        // up and a little aside, less crouched or prone, and adds to its drift (Bloom)
        Vector3 from = cannon ? Body.Muzzle : door ? Body.GunMuzzle : kit == "sniper" && Zoom > 0.5f ? HandAt(Body.Eye, AimDir, 0, 0.06f, 1.2f) : HandAt(Body.Eye, AimDir, 0.17f, 0.16f, 0.85f); // (at the scope: just under the eye, so its tracer runs up the middle)
        Vector3 dir = cannon ? Body.MuzzleDir : door ? Body.GunDir : Vector3.Normalize(Body.Eye + GunDir * AimDist - from);
        if (hands && Seat == 0 && !InCraft)
        {
            GunFeel f = Feel(kit);
            float hold = Steady(Stance, Downed) * (Stance == 2 ? 1.5f : 1); // prone: less wander, but the kick still shows
            Sway += new Vector2((Hash01(FrameCount, 5) - 0.5f) * f.Kick * 0.9f, f.Kick) * hold;
            Bloom += MathF.Max(0, MathF.Min(f.Bloom * hold, 0.035f - Bloom));
        }
        // the door guns: heavy rounds (they hurt armour, without the cannon's burst), carried on with the gunship's speed
        flying.Insert(0, new Round(FrameCount * 64 + (door ? 5 : 0), cannon || door, from + dir * 0.5f, dir * (cannon ? 300 : door ? 250 : kit == "sniper" ? 700 : 220) + (door ? Body.CraftVelocity : Vector3.Zero), 0, 0));
    }
    if (launcher && c.Fire && t >= NextFireAt && AtRockets > 0)
    {
        // the anti-tank rocket: slow off the tube, then it speeds up; it hurts armour
        NextFireAt = t + 2.5f;
        ShotsFired++;
        int left = AtRockets - 1;
        AtRockets = left;
        ShotNote = new Note($"rockets left: {left}", t);
        Vector3 tubeAt = HandAt(Body.Eye, AimDir, 0.2f, 0.1f, 0.7f);
        Vector3 tubeDir = Vector3.Normalize(Body.Eye + GunDir * AimDist - tubeAt);
        flying.Insert(0, new Round(FrameCount * 64 + 31, true, tubeAt + tubeDir * 0.3f, tubeDir * 90, 0, 0, true));
    }
    if (kit == "at" && AtRockets < 4 && Seat == 0)
    {
        // more rockets at the gunship or the start
        bool atCraft = k.Exists && !k.Lost && Vector3.Distance(Body.Player, Body.Craft) < 15;
        bool atStart = Vector2.Distance(new Vector2(Body.Player.X, Body.Player.Z), new Vector2(Server.StartX, Server.StartZ)) < 60
            && !(Server.KillX != 0 && MathF.Abs(Body.Player.X - Server.KillX) < 27 && MathF.Abs(Body.Player.Z - Server.KillZ) < 19); // not in the killhouse, close by
        if (atCraft || atStart) AtRockets = 4;
    }
    if (Seat == 0 && (MagIn < cap || Mags.Length < MagCount(kit) || Mags.Any(m => m < cap)) && MagKit != "")
    {
        // full magazines at the gunship or the start
        bool atCraft = k.Exists && !k.Lost && Vector3.Distance(Body.Player, Body.Craft) < 15;
        bool atStart = Vector2.Distance(new Vector2(Body.Player.X, Body.Player.Z), new Vector2(Server.StartX, Server.StartZ)) < 60
            && !(Server.KillX != 0 && MathF.Abs(Body.Player.X - Server.KillX) < 27 && MathF.Abs(Body.Player.Z - Server.KillZ) < 19); // not in the killhouse, close by
        if (atCraft || atStart) { MagIn = cap; Mags = [.. Enumerable.Repeat(cap, MagCount(kit))]; }
    }
    if (guns && c.Fire && t >= NextFireAt && k.Chin - ChinSince > 0)
    {
        // the chin guns: the chin gunner's aim; the pilot's on a lased spot, allowing for the gunship's speed, otherwise down the view; with its speed added and a scatter
        NextFireAt = t + 0.06f;
        ShotsFired++;
        ChinSince++;
        ChinUnsent++;
        float side = (FrameCount % 2) * 1.2f - 0.6f;
        // the pilot's: from the chin turret's muzzles, under the nose and ahead of it (the hull reaches 8.6 m forward), with the gunship's pitch
        Vector3 flatFwd = new Vector3(MathF.Sin(-Body.CraftYaw), 0, -MathF.Cos(-Body.CraftYaw));
        Vector3 noseUp = Vector3.UnitY * MathF.Cos(Body.CraftPitch) - flatFwd * MathF.Sin(Body.CraftPitch);
        Vector3 from = chinner ? Body.GunMuzzle : Body.Craft + noseDir * 9.8f + noseUp * 0.1f + new Vector3(MathF.Cos(-Body.CraftYaw), 0, MathF.Sin(-Body.CraftYaw)) * side * 0.2f + Body.CraftVelocity * dt;
        Vector3 look = chinner ? Body.GunDir : noseDir; // the pilot's: off the nose
        Vector3 v;
        if (snap is not null && !chinner)
        {
            Vector3 want = Vector3.Normalize(snap.Point - from) * 300 - Body.CraftVelocity;
            v = Vector3.Normalize(want) * 300 + Body.CraftVelocity;
        }
        else
        {
            float a = Hash01(FrameCount, 1) * MathF.Tau, r = Hash01(FrameCount, 2) * 0.03f;
            Vector3 up = MathF.Abs(look.Y) > 0.9f ? Vector3.UnitX : Vector3.UnitY;
            Vector3 x = Vector3.Normalize(Vector3.Cross(look, up)), y = Vector3.Cross(x, look);
            v = Vector3.Normalize(look + (x * MathF.Cos(a) + y * MathF.Sin(a)) * r * (chinner ? 0.5f : 1)) * 300 + Body.CraftVelocity;
        }
        flying.Insert(0, new Round(FrameCount * 64, true, from, v, 0, 0));
    }
    if (guns && c.Zoom && t >= NextRocketAt && k.Rockets - RocketsSince > 0)
    {
        NextRocketAt = t + 0.4f;
        RocketsSince++;
        ShotsFired++;
        // from the pods under the wing roots, clear of the hull: left and right in turn, a little ahead of the wing
        float side = (RocketsSince % 2) * 7f - 3.5f;
        Vector3 fwd = new Vector3(MathF.Sin(-Body.CraftYaw), 0, -MathF.Cos(-Body.CraftYaw));
        Vector3 from = Body.Craft + new Vector3(MathF.Cos(-Body.CraftYaw), 0, MathF.Sin(-Body.CraftYaw)) * side + fwd * 1.5f + new Vector3(0, 3.2f, 0);
        Vector3 dir = chinner ? Body.GunDir : snap is not null ? Vector3.Normalize(snap.Point - from) : noseDir;
        flying.Insert(0, new Round(FrameCount * 64 + 30, true, from, dir * 160 + Body.CraftVelocity * 0.5f, 0, 0, true, snap is not null && !chinner ? snap.Point : default, snap is not null && !chinner));
        spend.Add(new ClientAction("spend", 1, from, dir, 1));
    }
    if (pilot && c.Flare && t >= NextFlareAt && k.Flares > 0)
    {
        NextFlareAt = t + 1;
        spend.Add(new ClientAction("spend", 2, Body.Craft, Vector3.Zero, 1));
    }
    if (ChinUnsent > 0 && (t - ChinSentAt > 0.25f || !c.Fire))
    {
        spend.Add(new ClientAction("spend", 0, Vector3.Zero, Vector3.Zero, ChinUnsent));
        ChinUnsent = 0;
        ChinSentAt = t;
    }
    if (spend.Count > 0) SpendSent = new Sent(t, spend.ToImmutable());

    ImmutableArray<Round>.Builder next = ImmutableArray.CreateBuilder<Round>();
    ImmutableArray<RayQuery>.Builder queries = ImmutableArray.CreateBuilder<RayQuery>();
    ImmutableArray<Tracer>.Builder lines = ImmutableArray.CreateBuilder<Tracer>();
    ImmutableArray<ClientAction>.Builder actions = ImmutableArray.CreateBuilder<ClientAction>();
    int hits = 0;
    int n = 0;
    foreach (Round round in flying)
    {
        Round r = round;
        if (r.Pending != 0)
        {
            RayHit answer = Rays.FirstOrDefault(a => a.Query.Id == r.Pending);
            if (answer is null)
            {
                if (r.Age < 5) next.Add(r); // the host has not answered yet: wait
                continue;
            }
            if (answer.Distance < answer.Query.Range - 0.01f)
            {
                Vector3 end = answer.Query.From + answer.Query.Dir * answer.Distance;
                lines.Add(new Tracer(answer.Query.From, end, r.Cannon, true));
                int body = answer.Body;
                if (body >= 0 && !r.Cannon && IsArmour(answer.BodyKind))
                {
                    ShotNote = new Note("rifle rounds bounce off armour", t);
                    body = -1;
                }
                ImmutableArray<int>.Builder targets = ImmutableArray.CreateBuilder<int>();
                if (body >= 0) targets.Add(body);
                float splash = r.Rocket ? 10 : 4;
                if (r.Cannon && r.Id % 64 != 5)
                    foreach (EnemyBody e in Server.Enemies)
                        if (e.Id != body && (e.Kind == "Inf" || r.Rocket) && Vector3.Distance(e.Position, end) < (e.Kind == "Inf" ? splash : 6)) targets.Add(e.Id);
                foreach (int id in targets) actions.Add(new ClientAction(r.Rocket ? "rocket" : r.Cannon ? "cannon" : "hit", id, end, answer.Query.Dir, 0));
                if (targets.Count > 0) hits++;
                continue;
            }
            r = r with { Pending = 0 };
        }
        float life = r.Rocket ? 14 : r.Cannon ? 9f : 4.5f; // ranges about 2.7 km and 1 km
        if (r.Age >= life) continue;
        Vector3 vel = r.V;
        if (r.Guided)
        {
            // a guided rocket turns (1.5 rad/s at most) toward the lased spot
            Vector3 dir = Vector3.Normalize(vel), want = Vector3.Normalize(r.Goal - r.P);
            float ang = MathF.Acos(Math.Clamp(Vector3.Dot(dir, want), -1, 1)), turn = 1.5f * dt;
            Vector3 nd = ang <= turn || ang < 1e-4f ? want : Vector3.Normalize(Vector3.Lerp(dir, want, turn / ang));
            vel = nd * MathF.Min(260, vel.Length() + 120 * dt);
        }
        else if (r.Rocket) vel = Vector3.Normalize(vel) * MathF.Min(260, vel.Length() + 120 * dt);
        Vector3 p = r.P + vel * dt;
        Vector3 step = p - r.P;
        float len = step.Length();
        long qid = FrameCount * 64 + 1 + n++;
        queries.Add(new RayQuery(qid, r.Cannon ? "cannon" : "rifle", r.P, step / len, len, -1));
        lines.Add(new Tracer(r.P, p, r.Cannon, false));
        next.Add(r with { P = p, V = vel, Age = r.Age + dt, Pending = qid });
    }
    if (next.Count > 0 || MyRounds.Length > 0) MyRounds = next.ToImmutable();
    if (queries.Count > 0 || ShotQueries.Length > 0) ShotQueries = queries.ToImmutable();
    if (lines.Count > 0) Tracers = new Volley(t, lines.ToImmutable());
    if (actions.Count > 0)
    {
        HitsSent = new Sent(t, actions.ToImmutable());
        ShotsHit += hits;
        HitAt = t;
    }
}
