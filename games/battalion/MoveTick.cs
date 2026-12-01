// Phase 5: every AI unit moves along its plan.
void MoveTick(bool MoveNow)
{
    if (!MoveNow || Winner >= 0 || Map.N == 0 || Economy.Length < 2) return;
    var w = MakeWorld(Map, Settings, Battle, AllUnits);
    MovePhase(w);
    foreach (var u in w.U)
    {
        if (!u.Alive || IsPlayerT(u.Type)) continue;
        var e = new Entity(u.Id);
        Tile[e] = u.Tile;
        Motion[e] = MotionOf(u);
        Supply[e] = u.Supply;
        Combat[e] = CombatOf(u);
        Plan[e] = u.P;
        Mind[e] = MindOf(u);
    }
}
