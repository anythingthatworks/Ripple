// Phase 3: perception triggers (a new enemy spotted; a friendly seen that sees an enemy).
void PerceiveTick(Rising PerceiveNow)
{
    if (Winner >= 0 || Map.N == 0 || Economy.Length < 2) return;
    World w = MakeWorld(Map, Settings, Battle, AllUnits);
    Perceive(w);
    foreach (UnitState u in w.U)
    {
        if (!u.Alive) continue;
        Entity e = new Entity(u.Id);
        Senses[e] = SensesOf(u);
        Mind[e] = MindOf(u);
    }
}
