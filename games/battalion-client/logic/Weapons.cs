// Every frame: a pulled trigger fires a round when the weapon is ready (rifle 0.13 s, cannon 0.35 s), and every round in
// flight moves on. The host casts each round's step as a ray (from where it was to where it is now) against the ground,
// buildings and the enemies' hit boxes; when the answer says it hit an enemy body the hit goes to the server (a rifle does
// nothing to armour; the cannon also hits soldiers within 4 m). Rounds fall under gravity and give up after their range.
void Weapons(Written<float> Time)
{
    var t = Time.Value;
    var dt = DeltaTime;
    var c = Wants;
    var g = new Vector3(0, -9.8f, 0);
    var flying = MyRounds.ToBuilder();
    if (c.Fire && !Overview && !Down && Seat != 1 && t >= NextFireAt)
    {
        var cannon = Seat == 2;
        NextFireAt = t + (cannon ? 0.35f : 0.13f);
        ShotsFired++;
        var from = cannon ? Body.Muzzle : Body.Eye;
        var dir = cannon ? Body.MuzzleDir : LookDir(LookYaw, LookPitch);
        flying.Insert(0, new Round(FrameCount * 64, cannon, from + dir * 0.5f, dir * (cannon ? 1100 : 800), 0, 0));
    }
    var next = ImmutableArray.CreateBuilder<Round>();
    var queries = ImmutableArray.CreateBuilder<RayQuery>();
    var lines = ImmutableArray.CreateBuilder<Tracer>();
    var actions = ImmutableArray.CreateBuilder<ClientAction>();
    var hits = 0;
    var k = 0;
    foreach (var round in flying)
    {
        var r = round;
        if (r.Pending != 0)
        {
            var answer = Rays.FirstOrDefault(a => a.Query.Id == r.Pending);
            if (answer is null)
            {
                if (r.Age < 5) next.Add(r); // the host has not answered yet: wait
                continue;
            }
            if (answer.Distance < answer.Query.Range - 0.01f)
            {
                var end = answer.Query.From + answer.Query.Dir * answer.Distance;
                lines.Add(new Tracer(answer.Query.From, end, r.Cannon, true));
                var body = answer.Body;
                if (body >= 0 && !r.Cannon && IsArmour(answer.BodyKind))
                {
                    ShotNote = new Note("rifle rounds bounce off armour", t);
                    body = -1;
                }
                var targets = ImmutableArray.CreateBuilder<int>();
                if (body >= 0) targets.Add(body);
                if (r.Cannon)
                    foreach (var e in Server.Enemies)
                        if (e.Kind == "Inf" && e.Id != body && new Vector2(e.Position.X - end.X, e.Position.Z - end.Z).Length() < 4) targets.Add(e.Id);
                foreach (var id in targets) actions.Add(new ClientAction(r.Cannon ? "cannon" : "hit", id, end, answer.Query.Dir, 0));
                if (targets.Count > 0) hits++;
                continue;
            }
            r = r with { Pending = 0 };
        }
        var life = r.Cannon ? 2.5f : 1.2f;
        if (r.Age >= life) continue;
        var p = r.P + r.V * dt + g * (0.5f * dt * dt);
        var step = p - r.P;
        var len = step.Length();
        var qid = FrameCount * 64 + 1 + k++;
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
