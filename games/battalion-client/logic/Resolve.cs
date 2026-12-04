// The host cast last frame's rays: sight checks update what the bot can see (the rounds' rays are Weapons' business).
void Resolve(Written<ImmutableArray<RayHit>> Rays)
{
    var seen = ImmutableArray.CreateBuilder<int>();
    var looked = false;
    foreach (var r in Rays.Value)
    {
        if (r.Query.Kind != "los") continue;
        looked = true;
        if (r.Body == r.Query.Target) seen.Add(r.Body);
    }
    if (looked) BotSight = new Sight(Time, seen.ToImmutable());
}
