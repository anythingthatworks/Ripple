// The host cast last frame's rays. A shot that hit an enemy body is reported to the server (a rifle does nothing to armour);
// the 25 mm cannon also hits soldiers within 4 m of where it struck. Every shot leaves a tracer. Sight checks update what
// the bot can see.
void Resolve(Written<ImmutableArray<RayHit>> Rays)
{
    var actions = ImmutableArray.CreateBuilder<ClientAction>();
    var tracers = ImmutableArray.CreateBuilder<Tracer>();
    var seen = ImmutableArray.CreateBuilder<int>();
    var looked = false;
    var hits = 0;
    foreach (var r in Rays.Value)
    {
        if (r.Query.Kind == "los")
        {
            looked = true;
            if (r.Body == r.Query.Target) seen.Add(r.Body);
            continue;
        }
        var cannon = r.Query.Kind == "cannon";
        var end = r.Query.From + r.Query.Dir * r.Distance;
        tracers.Add(new Tracer(r.Query.From + r.Query.Dir * 1.5f, end, cannon));
        var body = r.Body;
        if (body >= 0 && !cannon && IsArmour(r.BodyKind))
        {
            ShotNote = new Note("rifle rounds bounce off armour", Time);
            body = -1;
        }
        var targets = ImmutableArray.CreateBuilder<int>();
        if (body >= 0) targets.Add(body);
        if (cannon)
            foreach (var e in Server.Enemies)
                if (e.Kind == "Inf" && e.Id != body && new Vector2(e.Position.X - end.X, e.Position.Z - end.Z).Length() < 4) targets.Add(e.Id);
        foreach (var id in targets) actions.Add(new ClientAction(cannon ? "cannon" : "hit", id, end, r.Query.Dir, 0));
        if (targets.Count > 0) hits++;
    }
    if (actions.Count > 0)
    {
        HitsSent = new Sent(Time, actions.ToImmutable());
        ShotsHit += hits;
        HitAt = Time;
    }
    if (tracers.Count > 0) Tracers = new Volley(Time, tracers.ToImmutable());
    if (looked) BotSight = new Sight(Time, seen.ToImmutable());
}
