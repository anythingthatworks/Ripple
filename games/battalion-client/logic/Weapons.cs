// Every frame: a pulled trigger fires a round when the weapon is ready (rifle 0.13 s, door gun 0.08 s, cannon 0.35 s), and every round in
// flight moves on. The host casts each round's step as a ray (from where it was to where it is now) against the ground,
// buildings and the enemies' hit boxes; when the answer says it hit an enemy body the hit goes to the server (a rifle does
// nothing to armour; the cannon also hits soldiers within 4 m). Rounds fall under gravity and give up after their range.
// With the rangefinder out (key 2) the trigger lases instead, four times a second: the host casts the beam (ground,
// buildings, trees and enemy bodies, out to 4 km), the range shows in the middle of the screen, and the mark goes to the
// server so every player sees the beam and a dot where it lands.
void Weapons(Written<float> Time)
{
    float t = Time.Value;
    float dt = DeltaTime;
    Controls c = Wants;

    // the rangefinder: last frame's beam, then this frame's
    if (LaserPending != 0)
    {
        RayHit beam = Rays.FirstOrDefault(a => a.Query.Id == LaserPending);
        if (beam is not null)
        {
            LaserPending = 0;
            if (beam.Distance < beam.Query.Range - 0.01f)
            {
                Vector3 end = beam.Query.From + beam.Query.Dir * beam.Distance;
                string what = beam.Body >= 0 ? $"   {beam.BodyKind}" : "";
                RangeNote = new Note($"RANGE {beam.Distance:0} m{what}", t);
                LaserSent = new Sent(t, [new ClientAction("laser", beam.Body, end, beam.Query.Dir, beam.Distance)]);
            }
            else RangeNote = new Note("RANGE ----   no return", t);
        }
        else if (t > NextLaserAt + 1) LaserPending = 0; // the host never answered (the view changed): try again
    }
    if (c.Fire && Tool == 2 && Walking && !Overview && !Down && LaserPending == 0 && t >= NextLaserAt)
    {
        long id = FrameCount * 64 + 63;
        LaserQueries = [new RayQuery(id, "laser", Body.Eye, AimDir, 4000, -1)];
        LaserPending = id;
        NextLaserAt = t + 0.25f;
    }
    else if (LaserQueries.Length > 0) LaserQueries = ImmutableArray<RayQuery>.Empty;

    bool door = Seat == 4 || Seat == 5; // the dropship's door guns: heavy rifle rounds, fast
    Vector3 g = Vector3.Zero; // bolts fly straight
    ImmutableArray<Round>.Builder flying = MyRounds.ToBuilder();
    if (c.Fire && !Overview && !Down && (Seat == 2 || door || (Walking && Tool == 1)) && t >= NextFireAt)
    {
        bool cannon = Seat == 2;
        NextFireAt = t + (cannon ? 0.35f : door ? 0.08f : 0.13f);
        ShotsFired++;
        Vector3 from = cannon ? Body.Muzzle : door ? Body.GunMuzzle : Body.Eye;
        Vector3 dir = cannon ? Body.MuzzleDir : door ? Body.GunDir : AimDir;
        flying.Insert(0, new Round(FrameCount * 64, cannon, from + dir * 0.5f, dir * (cannon ? 300 : door ? 250 : 220), 0, 0));
    }
    ImmutableArray<Round>.Builder next = ImmutableArray.CreateBuilder<Round>();
    ImmutableArray<RayQuery>.Builder queries = ImmutableArray.CreateBuilder<RayQuery>();
    ImmutableArray<Tracer>.Builder lines = ImmutableArray.CreateBuilder<Tracer>();
    ImmutableArray<ClientAction>.Builder actions = ImmutableArray.CreateBuilder<ClientAction>();
    int hits = 0;
    int k = 0;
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
                if (r.Cannon)
                    foreach (EnemyBody e in Server.Enemies)
                        if (e.Kind == "Inf" && e.Id != body && new Vector2(e.Position.X - end.X, e.Position.Z - end.Z).Length() < 4) targets.Add(e.Id);
                foreach (int id in targets) actions.Add(new ClientAction(r.Cannon ? "cannon" : "hit", id, end, answer.Query.Dir, 0));
                if (targets.Count > 0) hits++;
                continue;
            }
            r = r with { Pending = 0 };
        }
        float life = r.Cannon ? 9f : 4.5f; // ranges about 2.7 km and 1 km
        if (r.Age >= life) continue;
        Vector3 p = r.P + r.V * dt + g * (0.5f * dt * dt);
        Vector3 step = p - r.P;
        float len = step.Length();
        long qid = FrameCount * 64 + 1 + k++;
        queries.Add(new RayQuery(qid, r.Cannon ? "cannon" : "rifle", r.P, step / len, len, -1));
        lines.Add(new Tracer(r.P, p, r.Cannon, false));
        next.Add(r with { P = p, V = r.V + g * dt, Age = r.Age + dt, Pending = qid });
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
