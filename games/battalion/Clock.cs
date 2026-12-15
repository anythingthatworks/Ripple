// Every frame: the next phase of the AI tick, and the rounds move (taking in what the last fire phase launched). Rounds
// that go off are published in NetFx (and heavy ones as they start charging up: "charge") for half a second, so clients see each one whatever frame the network sends. Bodies
// slide from one tick's places to the next over the tick's ten frames, so a round meets them where clients draw them.
void Clock(Written<float> DeltaTime)
{
    int phase = (Phase + 1) % 10;
    Phase = phase;
    ImmutableArray<Round> fresh = Launched.Where(r => r.Seq > RoundsTaken).ToImmutableArray();
    float now = FxClock + DeltaTime.Value;
    FxClock = now;
    ImmutableArray<RoundFx> recent = NetFx.Where(x => x.T > now - 0.5f).ToImmutableArray();
    if (recent.Length != NetFx.Length) NetFx = recent;
    // heavy weapons charge up where everyone can see (for as long as their round waits: VX)
    ImmutableArray<RoundFx> charging = fresh.Where(r => r.Kind is "tank" or "rocket" && Placed.Has(new Entity(r.ShooterBody)))
        .Select(r => { Vector3 p = Placed[new Entity(r.ShooterBody)].To; return new RoundFx(r.Seq, now, "charge", r.Side, p.X, p.Y, p.Z, -r.Age, 0, 0); }).ToImmutableArray();
    if (charging.Length > 0) NetFx = recent = recent.AddRange(charging);
    if (Map.N == 0 || (Rounds.Length == 0 && fresh.Length == 0)) return;
    float f = phase == 9 ? 1 : (phase + 1) / 10f;
    (ImmutableArray<Round> flying, ImmutableArray<Impact> hits, ImmutableArray<Round> fired, long seq) = FlyRounds(Map, Settings.HexMeters, Settings.TickDt, Obstacles, Rounds.AddRange(fresh), Hitboxes, DeltaTime.Value, f, ImpactSeq);
    Rounds = flying;
    if (fresh.Length > 0) RoundsTaken = fresh.Max(r => r.Seq);
    if (fired.Length > 0) NetFx = recent.AddRange(fired.Select(r => new RoundFx(r.Seq, now, r.Kind, r.Side, r.P.X, r.P.Y, r.P.Z, r.V.X, r.V.Y, r.V.Z)));
    if (hits.Length > 0 || Impacts.Any(i => i.Seq <= ImpactsDone))
    {
        Impacts = [.. Impacts.Where(i => i.Seq > ImpactsDone), .. hits];
        ImpactSeq = seq;
    }
}
