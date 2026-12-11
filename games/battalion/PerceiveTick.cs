// Phase 3: perception triggers (a new enemy spotted; a friendly seen that sees an enemy; a target lost), answered at once.
void PerceiveTick(Rising PerceiveNow)
{
    if (Winner >= 0 || Map.N == 0 || Sides.Length < 2 || AiPaused) return;
    World w = MakeWorld(Map, Settings, Battle, AllUnits);
    Perceive(w);
    foreach (UnitState u in w.U)
    {
        if (!u.Alive) continue;
        Entity e = new Entity(u.Id);
        Senses[e] = SensesOf(u);
        Mind[e] = MindOf(u);
        if (IsPlayerT(u.Type)) continue;
        Plan[e] = u.P;
        Combat[e] = CombatOf(u);
        if (Logi[e] != LogiOf(u)) Logi[e] = LogiOf(u);
    }
}
