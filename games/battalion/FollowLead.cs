// A follower squad takes its lead squad's new plan (keeping its own place in the formation, see FollowDest) and its goal. A lead that stops
// to fire stops its squads where they are.
void FollowLead(World w, ref UnitState u)
{
    if (!HasUnit(w, u.Lead)) return;
    UnitState l = Un(w, u.Lead);
    u.GoalId = l.GoalId;
    u.GoalMode = l.GoalMode;
    if (u.P.T == l.P.T && u.P.Why.StartsWith($"with #{l.Id}:")) return;
    u.P = l.P with { With = l.P.Kind == "fire" ? -1 : l.Id, Dynamic = false, Track = false, Follow = false, StopAdj = false, Done = false, Moved = false, Why = $"with #{l.Id}: {l.P.Why}" };
    u.LastDecideT = w.T;
    u.TrigName = l.TrigName;
    u.Chain = $"follows lead squad #{l.Id} ({l.P.Node})";
}
