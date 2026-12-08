// One movement step toward NextTile.
void Advance(World w, ref UnitState u, float dt)
{
    float cost = MoveCost(w, u.Type, u.Tile, u.NextTile);
    if (float.IsPositiveInfinity(cost)) cost = 4; // walking back off a hex it should not have entered
    u.Prog += StepSpeed(w, u) * dt / cost;
    MarkMoving(w, ref u);
    if (u.Prog >= 1) ArriveStep(w, ref u);
}
