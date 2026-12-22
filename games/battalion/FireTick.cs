// Phase 6: trucks overrun, player hits and the rounds that hit land, every AI unit fires (its rounds take off: Launched,
// and go off one by one over the next seconds: Clock). The destroyed are removed (players and the vehicle are only downed); the dead and
// the wrecks stay where they fell (Fallen).
void FireTick(Rising FireNow)
{
    if (Winner >= 0 || Map.N == 0 || Sides.Length < 2 || AiPaused) return;
    World w = MakeWorld(Map, Settings, Battle, AllUnits);
    // where each unit's bodies are, and where its men fire from (out of their cover); worked out when asked for
    ObstacleGrid obs = Obstacles;
    System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Hitbox>> bodies = Hitboxes.Where(h => h.Body != -3).GroupBy(h => h.Unit).ToDictionary(g => g.Key, g => g.ToList());
    System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Vector3>> eyes = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Vector3>>();
    System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Vector3>> launchers = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<Vector3>>(); // and where its man with the rocket launcher does
    bool Clear(UnitState u, UnitState e, bool launcher)
    {
        if (!bodies.TryGetValue(u.Id, out System.Collections.Generic.List<Hitbox> men) || !bodies.TryGetValue(e.Id, out System.Collections.Generic.List<Hitbox> targets)) return false;
        if (!eyes.TryGetValue(u.Id, out System.Collections.Generic.List<Vector3> from))
        {
            eyes[u.Id] = from = new System.Collections.Generic.List<Vector3>();
            launchers[u.Id] = new System.Collections.Generic.List<Vector3>();
            foreach (Hitbox h in men)
            {
                CoverSpot spot = h.Body >= 0 && Covering.Has(new Entity(h.Body)) ? Covering[new Entity(h.Body)] : null;
                if (u.Type == UnitType.Tank) from.Add(h.To + new Vector3(0, 2, 0));
                else if (spot is null) from.Add(h.To + new Vector3(0, EyeUp(1), 0));
                else from.Add(new Vector3(spot.Peek.X, GroundY(Map, w.C.HexMeters, spot.Peek.X, spot.Peek.Y) - spot.Drop + EyeUp(spot.PeekStance), spot.Peek.Y));
                if (h.Arms is Arms.Tube or Arms.RifleAndTube) launchers[u.Id].Add(from[^1]);
            }
        }
        return CanHit(Map, w.C.HexMeters, obs, launcher ? launchers[u.Id] : from, targets);
    }
    System.Collections.Generic.Dictionary<int, float> hp = new System.Collections.Generic.Dictionary<int, float>();
    System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<(int Unit, int Body)>> riders = new System.Collections.Generic.Dictionary<int, System.Collections.Generic.List<(int Unit, int Body)>>();
    foreach ((Entity b, BodyInfo info) in Body)
    {
        hp[b.Id] = info.Hp;
        if (!HasUnit(w, info.Platoon) || Un(w, info.Platoon).Ride < 0) continue;
        int truck = Un(w, info.Platoon).Ride;
        if (!riders.TryGetValue(truck, out System.Collections.Generic.List<(int Unit, int Body)> aboard)) riders[truck] = aboard = new System.Collections.Generic.List<(int Unit, int Body)>();
        aboard.Add((info.Platoon, b.Id));
    }
    FirePhase(w, new FireField(Hitboxes, hp, obs, riders), Shots, ShotsDone, Impacts, ImpactsDone, Clear);
    System.Collections.Generic.Dictionary<int, int> living = new System.Collections.Generic.Dictionary<int, int>();
    foreach ((Entity b, BodyInfo info) in Body)
    {
        bool gone = info.Platoon < w.Ix.Length && w.Ix[info.Platoon] >= 0 && !HasUnit(w, info.Platoon); // its unit is destroyed (a truck overrun, the last man hit)
        if (hp[b.Id] > 0 && !gone)
        {
            living[info.Platoon] = (living.TryGetValue(info.Platoon, out int n) ? n : 0) + 1;
            if (hp[b.Id] != info.Hp) Body[b] = info with { Hp = hp[b.Id] };
            continue;
        }
        Body.Remove(b);
        if (Covering.Has(b)) Covering.Remove(b);
        if (Station.Has(b)) Station.Remove(b);
        if (!Placed.Has(b)) continue;
        BodyAt at = Placed[b];
        Fallen[b] = new FallenAt(at.To.X, at.To.Z, at.Yaw, at.Turret, at.Kind, at.Side, at.Arms, w.T);
        Placed.Remove(b);
    }
    for (int i = 0; i < w.U.Length; i++)
        if (w.U[i].Alive && !IsPlayerT(w.U[i].Type) && living.TryGetValue(w.U[i].Id, out int men)) w.U[i].Fit = 100f * men / w.C.Types[(int)w.U[i].Type].Bodies;
    foreach ((Entity b, FallenAt f) in Fallen) if (w.T - f.T > w.C.FallenSeconds) Destroy(b);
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
