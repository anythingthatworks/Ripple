// Phase 5: every AI unit moves along its plan, on foot or on its trucks.
void MoveTick(Rising MoveNow)
{
    if (Winner >= 0 || Map.N == 0 || Sides.Length < 2 || AiPaused) return;
    World w = MakeWorld(Map, Settings, Battle, AllUnits);
    // where the gunship is, while a Gepard's radar has it
    Vector2? air = null;
    if (AaSpin.Count > 0) foreach ((Entity _, CraftState cs) in Craft) air = new Vector2(cs.Position.X, cs.Position.Z);
    MovePhase(w, LiveStrategy, Layout, air);
    if (w.Log.Count > 0) Events = MergeEvents(Events, w.Log);
    if (w.F[0].S != Sides[0] || w.F[1].S != Sides[1]) Sides = [w.F[0].S, w.F[1].S]; // assaults that broke (FallBackPhase)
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
