// Queues a trigger for the unit's next decision (player units have no AI and ignore them).
void Trigger(World w, ref UnitState u, string kind, string detail)
{
    if (!u.Alive || IsPlayerT(u.Type)) return;
    if (u.Pending.Length < 12) u.Pending = u.Pending.Add(new Trig(w.T, kind, detail));
}
