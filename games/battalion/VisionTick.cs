// Phase 1: who sees what; each side's contacts.
void VisionTick(Rising VisionNow)
{
    if (Winner >= 0 || Map.N == 0 || Sides.Length < 2 || AiPaused) return;
    World w = MakeWorld(Map, Settings, Battle, AllUnits);
    UpdateVision(w);
    foreach (UnitState u in w.U) Senses[new Entity(u.Id)] = SensesOf(u);
    Contacts = [w.F[0].Contacts.ToImmutable(), w.F[1].Contacts.ToImmutable()];
    Sight = [Keep(Sight.Length > 0 ? Sight[0] : default, w.F[0].VisCnt), Keep(Sight.Length > 1 ? Sight[1] : default, w.F[1].VisCnt)];
    Events = MergeEvents(Events, w.Log);
}
