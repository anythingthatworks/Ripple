// A unit's plan has come to its end (arrived, hold over, target lost, ...): it is marked done and the unit gets the trigger, once.
// Follower squads do not decide (their lead's plan ends for them).
void PlanOver(World w, ref UnitState u, string kind, string detail)
{
    if (u.P.Done || !u.Alive || IsPlayerT(u.Type) || (u.Lead >= 0 && u.Lead != u.Id && HasUnit(w, u.Lead))) return;
    u.P = u.P with { Done = true };
    Trigger(w, ref u, kind, detail);
}
