// Phase 5: every AI unit moves along its plan.
void MoveTick(Rising MoveNow)
{
    if (Winner >= 0 || Map.N == 0 || Sides.Length < 2 || AiPaused) return;
    World w = MakeWorld(Map, Settings, Battle, AllUnits);
    MovePhase(w, LiveStrategy);
    foreach (UnitState u in w.U)
    {
        if (!u.Alive || IsPlayerT(u.Type)) continue;
        Entity e = new Entity(u.Id);
        Tile[e] = u.Tile;
        Motion[e] = MotionOf(u);
        Supply[e] = u.Supply;
        Combat[e] = CombatOf(u);
        Plan[e] = u.P;
        Mind[e] = MindOf(u);
        if (Logi[e] != LogiOf(u)) Logi[e] = LogiOf(u);
    }
}
