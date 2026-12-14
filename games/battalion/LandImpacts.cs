// The rounds that hit since the last fire phase do their damage: a bullet or shell to the unit whose body it hit (and that
// body's health), an artillery shell to every enemy within a hex of where it landed (full on its hex, splash around), as
// the testbed's direct and indirect fire did, each its share of its volley. Hits are summed per shooter and target, so a
// volley lands as one hit. Returns the health each hit body lost. While Config.NoDamage, nothing happens.
ImmutableArray<(int Body, float Hp)> LandImpacts(World w, ImmutableArray<Impact> impacts, long done)
{
    if (w.C.NoDamage) return ImmutableArray<(int Body, float Hp)>.Empty;
    ImmutableArray<(int, float)>.Builder hp = ImmutableArray.CreateBuilder<(int, float)>();
    System.Collections.Generic.SortedDictionary<(int A, int T), float> acc = new System.Collections.Generic.SortedDictionary<(int A, int T), float>();
    System.Collections.Generic.Dictionary<int, UnitState> shooters = new System.Collections.Generic.Dictionary<int, UnitState>();
    void Add(int a, int t, float d) => acc[(a, t)] = (acc.TryGetValue((a, t), out float was) ? was : 0) + d;
    foreach (Impact imp in impacts)
    {
        if (imp.Seq <= done) continue;
        Round r = imp.R;
        UnitState from = HasUnit(w, r.Shooter) ? w.U[w.Ix[r.Shooter]] : r.From.Unit;
        shooters[r.Shooter] = from;
        if (r.Kind == "art")
        {
            int tile = HexAt(w.M, w.C.HexMeters, imp.At.X, imp.At.Z);
            AddScar(w, tile, w.C.ScarArt * r.Share);
            foreach (int n in w.M.Nb[tile]) AddScar(w, n, w.C.ScarArtSplash * r.Share);
            Degrade(w, tile, w.C.ArtVeg * r.Share);
            for (int j = 0; j < w.U.Length; j++)
            {
                ref UnitState v = ref w.U[j];
                if (!v.Alive || v.Side == r.Side) continue;
                float d = UDistT(w, v, tile);
                if (d > 1) continue;
                if (r.Hidden) v.LastUnseenArtT = w.T;
                Add(r.Shooter, v.Id, ComputeDamage(w, from, v, false, d >= 0.5f, r.Unseen) * DamageScale(v.Type) * r.Share);
            }
            continue;
        }
        if (!HasUnit(w, imp.Unit)) continue;
        UnitState t = w.U[w.Ix[imp.Unit]];
        if (!t.Alive || t.Side == r.Side) continue;
        float dmg = ComputeDamage(w, from, t, r.Assault, false, false) * DamageScale(t.Type) * r.Share;
        Add(r.Shooter, t.Id, dmg);
        AddScar(w, t.Tile, w.C.ScarHit * r.Share);
        Degrade(w, t.Tile, w.C.HitVeg * r.Share);
        if (imp.Body >= 0) hp.Add((imp.Body, dmg * Tc(w, t.Type).Bodies));
    }
    foreach (((int s, int ti), float dmg) in acc)
    {
        if (!HasUnit(w, ti)) continue;
        ref UnitState t = ref Un(w, ti);
        if (!t.Alive) continue;
        if (HasUnit(w, s)) ApplyHit(w, ref Un(w, s), ref t, dmg);
        else
        {
            UnitState a = shooters[s];
            ApplyHit(w, ref a, ref t, dmg);
        }
    }
    return hp.ToImmutable();
}
