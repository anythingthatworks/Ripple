// Phase 3: perception triggers (a new enemy spotted; a friendly seen that sees an enemy).
void PerceiveTick(bool PerceiveNow)
{
    if (!PerceiveNow || Winner >= 0 || Map.N == 0 || Economy.Length < 2) return;
    var w = MakeWorld(Map, Settings, Battle, AllUnits);
    Perceive(w);
    foreach (var u in w.U)
    {
        if (!u.Alive) continue;
        var e = new Entity(u.Id);
        Senses[e] = SensesOf(u);
        Mind[e] = MindOf(u);
    }
}
