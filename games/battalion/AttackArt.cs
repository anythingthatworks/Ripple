// v3 artillery: fire on the target with the highest expected damage from this hex (whatever the odds; withdraw handles danger).
(bool, PlanState, string) AttackArt(World w, UnitState u, Ctx k)
{
    if (AbandonedNear(w, u, u.Tile)) return (false, null, "inside recently abandoned area");
    int t = PickArtTarget3(w, u, k);
    if (t < 0) return (false, null, "no target in range");
    return (true, new PlanState { Kind = "fire", Dest = u.Tile, Target = t, Why = $"fire mission on #{t} (expected damage)" }, $"target #{t}");
}
