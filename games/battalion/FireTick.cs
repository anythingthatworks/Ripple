// Phase 6: trucks overrun, player hits and the rounds that hit land, every AI unit fires (its rounds take off: Launched,
// and go off one by one over the next seconds: Clock). The destroyed are removed (players and the vehicle are only downed).
void FireTick(Rising FireNow)
{
    if (Winner >= 0 || Map.N == 0 || Economy.Length < 2) return;
    var w = MakeWorld(Map, Settings, Battle, AllUnits);
    var lost = new System.Collections.Generic.SortedDictionary<int, float>();
    foreach (var (body, hp) in FirePhase(w, Shots, ShotsDone, Impacts, ImpactsDone)) lost[body] = (lost.TryGetValue(body, out var hadB) ? hadB : 0) + hp;
    foreach (var s in Shots)
    {
        if (s.Seq <= ShotsDone || s.Body < 0) continue;
        var target = new Entity(s.Target);
        if (Unit.Has(target) && !(w.C.Types[(int)Unit[target]].Hard && !s.Cannon)) lost[s.Body] = (lost.TryGetValue(s.Body, out var hadS) ? hadS : 0) + s.Damage;
    }
    foreach (var (id, hp) in lost)
    {
        var b = new Entity(id);
        if (Body.Has(b)) Body[b] = Body[b] with { Hp = Body[b].Hp - hp };
    }
    if (Shots.Length > 0) ShotsDone = Shots.Max(s => s.Seq);
    if (Impacts.Length > 0 && Impacts.Max(i => i.Seq) != ImpactsDone) ImpactsDone = Impacts.Max(i => i.Seq);
    foreach (var u in w.U)
    {
        var e = new Entity(u.Id);
        if (!u.Alive && !IsPlayerT(u.Type))
        {
            Destroy(e);
            foreach (var (b, info) in Body) if (info.Platoon == u.Id) Destroy(b);
            continue;
        }
        Strength[e] = u.Strength;
        Supply[e] = u.Supply;
        Combat[e] = CombatOf(u);
        Wounds[e] = WoundsOf(u);
        Mind[e] = MindOf(u);
        Senses[e] = SensesOf(u);
    }
    Contacts = [w.F[0].Contacts.ToImmutable(), w.F[1].Contacts.ToImmutable()];
    Pins = [w.F[0].Pin.ToImmutable(), w.F[1].Pin.ToImmutable()];
    Economy = [w.F[0].E, w.F[1].E];
    Scar = Keep(Scar, w.Scar);
    VegHP = Keep(VegHP, w.VegHP);
    var forest = Keep(Forest, w.Forest);
    if (forest != Forest) Forest = forest; // only when a forest is gone: Obstacles is costly to rebuild
    Shattered = Keep(Shattered, w.Shattered);
    Wreck = Keep(Wreck, w.Wreck);
    var rounds = LaunchRounds(w, Hitboxes, RoundSeq);
    if (rounds.Length > 0)
    {
        Launched = rounds;
        RoundSeq = rounds[^1].Seq;
    }
    Events = MergeEvents(Events, w.Log);
}
