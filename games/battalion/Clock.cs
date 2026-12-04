// Every frame: the next phase of the AI tick, and the rounds in flight move (taking in what the last fire phase launched).
// Bodies slide from one tick's places to the next over the tick's ten frames, so a round meets them where clients draw them.
void Clock(Written<float> DeltaTime)
{
    var phase = (Phase + 1) % 10;
    Phase = phase;
    var fresh = Launched.Where(r => r.Seq > RoundsTaken).ToImmutableArray();
    if (Map.N == 0 || (Rounds.Length == 0 && fresh.Length == 0)) return;
    var f = phase == 9 ? 1 : (phase + 1) / 10f;
    var (flying, hits, seq) = FlyRounds(Map, Settings.HexMeters, Rounds.AddRange(fresh), Hitboxes, DeltaTime.Value, f, ImpactSeq);
    Rounds = flying;
    if (fresh.Length > 0) RoundsTaken = fresh.Max(r => r.Seq);
    if (hits.Length > 0 || Impacts.Any(i => i.Seq <= ImpactsDone))
    {
        Impacts = [.. Impacts.Where(i => i.Seq > ImpactsDone), .. hits];
        ImpactSeq = seq;
    }
}
