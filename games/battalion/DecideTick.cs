// Phase 4: units with waiting triggers decide (AI v3; trucks run the logistics tree). The battalions clients inspect are
// explained to them (NetDecisions).
void DecideTick(Rising DecideNow)
{
    if (Winner >= 0 || Map.N == 0 || Economy.Length < 2) return;
    World w = MakeWorld(Map, Settings, Battle, AllUnits);
    DecidePhase(w);
    foreach (UnitState u in w.U)
    {
        if (!u.Alive || IsPlayerT(u.Type)) continue;
        Entity e = new Entity(u.Id);
        Plan[e] = u.P;
        Mind[e] = MindOf(u);
        Combat[e] = CombatOf(u);
        if (Logi[e] != LogiOf(u)) Logi[e] = LogiOf(u);
    }
    ImmutableArray<NetDecision> nd = Inspecting.Values.Distinct().Where(id => HasUnit(w, id)).Select(id => DecisionOf(w, id)).ToImmutableArray();
    if (nd.Length > 0 || NetDecisions.Length > 0) NetDecisions = nd;
    Events = MergeEvents(Events, w.Log);
}
