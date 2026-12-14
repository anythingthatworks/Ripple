// A hit lands: the target is pinned, takes damage, is suppressed and gets a trigger (shelled too, by artillery); friendlies watching get one too.
void ApplyHit(World w, ref UnitState a, ref UnitState t, float dmg)
{
    w.F[a.Side].Pin[t.Id] = w.T;
    bool blind = t.Type == UnitType.Log && a.Type == UnitType.Player; // trucks cannot perceive players: only the strength loss
    a.LastContactT = w.T;
    if (!blind)
    {
        t.LastContactT = w.T;
        Trigger(w, ref t, "took damage", $"from #{a.Id}");
        if (a.Type == UnitType.Art) Trigger(w, ref t, "shelled", $"by battery #{a.Id}");
        t.Supp = Math.Min(1, t.Supp + dmg * w.C.SuppPerDmg * (a.Type == UnitType.Art ? w.C.SuppArtMult : 1));
        t.LastHitT = w.T;
        t.LastHitBy = a.Id;
    }
    WitnessHit(w, t, a);
    t.Strength -= dmg;
    ImmutableArray<HitRec> hits = t.Hits.Insert(0, new HitRec(w.T, a.Id, a.Type, Rnd2(dmg)));
    t.Hits = hits.Length > 8 ? hits.RemoveAt(8) : hits;
    if (t.Strength < 0.05f)
    {
        a.Kills++;
        Kill(w, ref t, a.Id);
    }
}
