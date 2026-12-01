// Phase 1: who sees what; each side's contacts.
void VisionTick(bool VisionNow)
{
    if (!VisionNow || Winner >= 0 || Map.N == 0 || Economy.Length < 2) return;
    var w = MakeWorld(Map, Settings, Battle, AllUnits);
    UpdateVision(w);
    foreach (var u in w.U) Senses[new Entity(u.Id)] = SensesOf(u);
    Contacts = [w.F[0].Contacts.ToImmutable(), w.F[1].Contacts.ToImmutable()];
    Sight = [Keep(Sight.Length > 0 ? Sight[0] : default, w.F[0].VisCnt), Keep(Sight.Length > 1 ? Sight[1] : default, w.F[1].VisCnt)];
    Events = MergeEvents(Events, w.Log);
}
