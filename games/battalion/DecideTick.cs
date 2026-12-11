// Phase 4: the battalions clients inspect are explained to them (NetDecisions), twice a second. (Units decide in the phase their
// triggers come in, see DecidePhase.)
void DecideTick(Rising DecideNow)
{
    if (Winner >= 0 || Map.N == 0 || Sides.Length < 2 || AiPaused) return;
    if (Inspecting.Count == 0)
    {
        if (NetDecisions.Length > 0) NetDecisions = ImmutableArray<NetDecision>.Empty;
        return;
    }
    World w = MakeWorld(Map, Settings, Battle, AllUnits);
    NetDecisions = Inspecting.Values.Distinct().Where(id => HasUnit(w, id)).Select(id => DecisionOf(w, id)).ToImmutableArray();
}
