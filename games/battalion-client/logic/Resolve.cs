// The host cast last frame's rays: sight checks update what the bot can see (the rounds' rays are Weapons' business).
void Resolve(Written<ImmutableArray<RayHit>> Rays)
{
    ImmutableArray<int>.Builder seen = ImmutableArray.CreateBuilder<int>();
    bool looked = false;
    foreach (RayHit r in Rays.Value)
    {
        if (r.Query.Kind != "los") continue;
        looked = true;
        if (r.Body == r.Query.Target) seen.Add(r.Body);
    }
    if (looked) BotSight = new Sight(Time, seen.ToImmutable());
}
