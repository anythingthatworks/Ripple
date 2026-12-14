// Phase 6: trucks overrun, player hits and the rounds that hit land, every AI unit fires (its rounds take off: Launched,
// and go off one by one over the next seconds: Clock). The destroyed are removed (players and the vehicle are only downed).
void FireTick(Rising FireNow)
{
    if (Winner >= 0 || Map.N == 0 || Sides.Length < 2 || AiPaused) return;
    World w = MakeWorld(Map, Settings, Battle, AllUnits);
    // where each unit's bodies are, and where its men fire from (out of their cover); worked out when asked for
    ObstacleGrid obs = Obstacles;
    System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Hitbox>> bodies = Hitboxes.GroupBy(h => h.Unit).ToDictionary(g => g.Key, g => g.ToList());
    System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Vector3>> eyes = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Vector3>>();
    bool Clear(UnitState u, UnitState e)
    {
        if (!bodies.TryGetValue(u.Id, out System.Collections.Generic.List<Hitbox> men) || !bodies.TryGetValue(e.Id, out System.Collections.Generic.List<Hitbox> targets)) return false;
        if (!eyes.TryGetValue(u.Id, out System.Collections.Generic.List<Vector3> from))
        {
            eyes[u.Id] = from = new System.Collections.Generic.List<Vector3>();
            foreach (Hitbox h in men)
            {
                CoverSpot spot = h.Body >= 0 && Covering.Has(new Entity(h.Body)) ? Covering[new Entity(h.Body)] : null;
                if (u.Type == UnitType.Tank) from.Add(h.To + new Vector3(0, 2, 0));
                else if (spot is null) from.Add(h.To + new Vector3(0, EyeUp(1), 0));
                else from.Add(new Vector3(spot.Peek.X, GroundY(Map, w.C.HexMeters, spot.Peek.X, spot.Peek.Y) + EyeUp(spot.PeekStance), spot.Peek.Y));
            }
        }
        return CanHit(Map, w.C.HexMeters, obs, from, targets);
    }
    System.Collections.Generic.SortedDictionary<int, float> lost = new System.Collections.Generic.SortedDictionary<int, float>();
    foreach ((int body, float hp) in FirePhase(w, Shots, ShotsDone, Impacts, ImpactsDone, Clear)) lost[body] = (lost.TryGetValue(body, out float hadB) ? hadB : 0) + hp;
    foreach (PlayerShot s in Shots)
    {
        if (s.Seq <= ShotsDone || s.Body < 0) continue;
        Entity target = new Entity(s.Target);
        if (Unit.Has(target) && !(w.C.Types[(int)Unit[target]].Hard && !s.Cannon)) lost[s.Body] = (lost.TryGetValue(s.Body, out float hadS) ? hadS : 0) + s.Damage;
    }
    foreach ((int id, float hp) in lost)
    {
        Entity b = new Entity(id);
        if (Body.Has(b)) Body[b] = Body[b] with { Hp = Body[b].Hp - hp };
    }
    if (Shots.Length > 0) ShotsDone = Shots.Max(s => s.Seq);
    if (Impacts.Length > 0 && Impacts.Max(i => i.Seq) != ImpactsDone) ImpactsDone = Impacts.Max(i => i.Seq);
    bool burnt = Keep(Forest, w.Forest) != Forest; // a forest is gone: everyone looks again (UpdateVision)
    foreach (UnitState unit in w.U)
    {
        UnitState u = burnt ? unit with { Vis = ImmutableArray<int>.Empty } : unit;
        Entity e = new Entity(u.Id);
        if (!u.Alive && !IsPlayerT(u.Type))
        {
            Destroy(e);
            foreach ((Entity b, BodyInfo info) in Body) if (info.Platoon == u.Id) Destroy(b);
            continue;
        }
        Strength[e] = u.Strength;
        Supply[e] = u.Supply;
        Combat[e] = CombatOf(u);
        Wounds[e] = WoundsOf(u);
        Mind[e] = MindOf(u);
        Senses[e] = SensesOf(u);
        if (IsPlayerT(u.Type)) continue;
        Plan[e] = u.P;
        if (Logi[e] != LogiOf(u)) Logi[e] = LogiOf(u);
    }
    Contacts = [w.F[0].Contacts.ToImmutable(), w.F[1].Contacts.ToImmutable()];
    Pins = [w.F[0].Pin.ToImmutable(), w.F[1].Pin.ToImmutable()];
    Sides = [w.F[0].S, w.F[1].S];
    Scar = Keep(Scar, w.Scar);
    VegHP = Keep(VegHP, w.VegHP);
    ImmutableArray<bool> forest = Keep(Forest, w.Forest);
    if (forest != Forest) Forest = forest; // only when a forest is gone: Obstacles is costly to rebuild
    Shattered = Keep(Shattered, w.Shattered);
    Wreck = Keep(Wreck, w.Wreck);
    ImmutableArray<Round> rounds = LaunchRounds(w, Hitboxes, RoundSeq);
    if (rounds.Length > 0)
    {
        Launched = rounds;
        RoundSeq = rounds[^1].Seq;
    }
    Events = MergeEvents(Events, w.Log);
}
