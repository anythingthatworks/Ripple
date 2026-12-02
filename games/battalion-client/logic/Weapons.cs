// Every frame: a pulled trigger fires when the weapon is ready (rifle 0.13 s, cannon 0.35 s), as a ray for the host to cast.
void Weapons(Written<float> Time)
{
    var t = Time.Value;
    var c = Wants;
    var fired = ImmutableArray<RayQuery>.Empty;
    if (c.Fire && !Overview && !Down && Seat != 1 && t >= NextFireAt)
    {
        var cannon = Seat == 2;
        NextFireAt = t + (cannon ? 0.35f : 0.13f);
        ShotsFired++;
        var from = cannon ? Body.Muzzle : Body.Eye;
        var dir = cannon ? Body.MuzzleDir : LookDir(LookYaw, LookPitch);
        fired = [new RayQuery(FrameCount * 8, cannon ? "cannon" : "rifle", from, dir, cannon ? 1600 : 700, -1)];
    }
    if (fired.Length > 0 || ShotQueries.Length > 0) ShotQueries = fired;
}
