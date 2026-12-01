// Phase 6: trucks overrun, player hits land, every AI unit fires. The destroyed are removed (players and the vehicle are
// only downed).
void FireTick(bool FireNow)
{
    if (!FireNow || Winner >= 0 || Map.N == 0 || Economy.Length < 2) return;
    var w = MakeWorld(Map, Settings, Battle, AllUnits);
    FirePhase(w, Shots, ShotsDone);
    foreach (var s in Shots)
    {
        if (s.Seq <= ShotsDone || s.Body < 0) continue;
        var b = new Entity(s.Body);
        if (Body.Has(b) && !(w.C.Types[(int)Unit[new Entity(s.Target)]].Hard && !s.Cannon)) Body[b] = Body[b] with { Hp = Body[b].Hp - s.Damage };
    }
    if (Shots.Length > 0) ShotsDone = Shots.Max(s => s.Seq);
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
    Forest = Keep(Forest, w.Forest);
    Shattered = Keep(Shattered, w.Shattered);
    Wreck = Keep(Wreck, w.Wreck);
    NetFx = w.Fx.ToImmutable();
    Events = MergeEvents(Events, w.Log);
}
