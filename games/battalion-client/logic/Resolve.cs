// The host cast last frame's rays: sight checks update what the bot can see (the rounds' rays are Weapons' business). Then spotting: enemies
// this player can see near the middle of his view (within 25 degrees and 500 m) are spotted for the whole squad. Four of them a frame get a
// sight check (a ray, answered next frame: it reached him or hit him), and what was seen goes to the server twice a second.
void Resolve(Written<ImmutableArray<RayHit>> Rays)
{
    ImmutableArray<int>.Builder visible = ImmutableArray.CreateBuilder<int>();
    bool looked = false;
    foreach (RayHit r in Rays.Value)
    {
        if (r.Query.Kind != "los") continue;
        looked = true;
        if (r.Body == r.Query.Target) visible.Add(r.Body);
    }
    if (looked) BotSight = new Sight(Time, visible.ToImmutable());

    float t = Time;
    long frame = FrameCount;
    // what the crosshair is on, and the next ray to find it
    foreach (RayHit a in Rays.Value) if (a.Query.Kind == "aim") AimDist = Math.Clamp(a.Distance, 2, 1500);
    bool aiming = (Walking || (Seat == 3 && InCraft)) && Server.Me.Exists && !Down && !Overview; // the pilot too: his rounds meet the view's line there
    if (aiming) AimQueries = [new RayQuery(-(frame * 8 + 7), "aim", Body.Eye, AimDir, 1500, -1)];
    else if (AimQueries.Length > 0) AimQueries = ImmutableArray<RayQuery>.Empty;
    ImmutableArray<int>.Builder seen = SpotSeen.ToBuilder();
    foreach (RayHit a in Rays.Value)
        if (a.Query.Kind == "spot" && (a.Body == a.Query.Target || a.Distance >= a.Query.Range - 2.5f) && !seen.Contains(a.Query.Target)) seen.Add(a.Query.Target);
    if (seen.Count > 0 && t - SpotSentAt > 0.5f)
    {
        SpotSent = new Sent(t, seen.Select(id => new ClientAction("spot", id, Vector3.Zero, Vector3.Zero, 0)).ToImmutableArray());
        SpotSentAt = t;
        seen.Clear();
    }
    if (seen.Count != SpotSeen.Length) SpotSeen = seen.ToImmutable();
    if (!Server.Me.Exists || Down || Overview || Seat == 1 || Seat == 2)
    {
        if (SpotQueries.Length > 0) SpotQueries = ImmutableArray<RayQuery>.Empty;
        return;
    }
    Vector3 eye = Body.Eye, dir = Body.ViewDir;
    float cone = MathF.Cos(25 * MathF.PI / 180);
    EnemyBody[] near = Server.Enemies.Where(e => !Server.Spots.Contains(e.Id) && Vector3.Distance(e.Position, eye) < 500 && Vector3.Distance(e.Position, eye) > 1
        && Vector3.Dot(Vector3.Normalize(e.Position - eye), dir) > cone).ToArray();
    if (near.Length == 0)
    {
        if (SpotQueries.Length > 0) SpotQueries = ImmutableArray<RayQuery>.Empty;
        return;
    }
    int from = (int)(frame * 4 % near.Length);
    SpotQueries = Enumerable.Range(0, Math.Min(4, near.Length)).Select(i => near[(from + i) % near.Length])
        .Select((e, i) => new RayQuery(-(frame * 8 + i + 1), "spot", eye, Vector3.Normalize(e.Position - eye), Vector3.Distance(e.Position, eye), e.Id)).ToImmutableArray();
}
