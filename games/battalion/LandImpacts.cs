// What the rounds did since the last fire phase. A bullet, rocket or tank shell hurts the one body it hit (RoundDamage), a shell, or a rocket that
// met anything, also whoever its burst reaches (BlastDamage), unless a wall or a tree is in between. In a town some rounds
// that would have hit strike a wall; a trench stops them by itself (HitsLip). Whatever comes close, hit or miss, keeps heads down (suppression), shells most of all. A truck that is
// hit may have its riders hit in it. A unit's strength is the health of its bodies together, so what a body loses its unit loses, and the dead are dead.
// Hits are summed per shooter and target. While Config.NoDamage, nothing happens.
void LandImpacts(World w, FireField field, ImmutableArray<Impact> impacts, long done)
{
    if (w.C.NoDamage) return;
    System.Collections.Generic.SortedDictionary<(int A, int T), float> acc = new System.Collections.Generic.SortedDictionary<(int A, int T), float>();
    System.Collections.Generic.Dictionary<int, UnitState> shooters = new System.Collections.Generic.Dictionary<int, UnitState>();
    void Hurt(Round r, int unit, int body, float amount)
    {
        if (amount <= 0 || !HasUnit(w, unit)) return;
        UnitState t = Un(w, unit);
        if (t.Side == r.Side) return;
        float loss = amount;
        if (body >= 0)
        {
            if (!field.Hp.TryGetValue(body, out float hp) || hp <= 0) return;
            loss = hp - amount < 1 ? hp : amount;
            field.Hp[body] = hp - loss;
            loss /= Tc(w, t.Type).Bodies;
            if (t.Type == UnitType.Log && field.Hp[body] <= 0 && field.Riders.TryGetValue(unit, out System.Collections.Generic.List<(int Unit, int Body)> aboard))
            {
                // a truck goes up with its riders: those of the other truck are not hurt
                int trucks = Math.Max(1, (int)MathF.Ceiling(t.Strength / 100 * Tc(w, t.Type).Bodies - 0.01f));
                foreach ((int ru, int rb) in aboard)
                    if (Hash01(r.Seq * 1000 + rb, 25) < 1f / trucks) Hurt(r, ru, rb, 140 * Hash01(r.Seq * 1000 + rb, 26));
            }
        }
        acc[(r.Shooter, unit)] = (acc.TryGetValue((r.Shooter, unit), out float was) ? was : 0) + loss;
    }
    void Pin(int unit, float by)
    {
        if (!HasUnit(w, unit)) return;
        ref UnitState t = ref Un(w, unit);
        t.Supp = Math.Min(1, t.Supp + by * (Tc(w, t.Type).Hard ? 0.25f : 1));
    }
    foreach (Impact imp in impacts)
    {
        if (imp.Seq <= done) continue;
        Round r = imp.R;
        shooters[r.Shooter] = HasUnit(w, r.Shooter) ? Un(w, r.Shooter) : r.From.Unit;
        if (imp.Body == -2) // it went by
        {
            if (HasUnit(w, imp.Unit) && !Tc(w, Un(w, imp.Unit).Type).Hard) Pin(imp.Unit, w.C.SuppNear);
            continue;
        }
        bool art = r.Kind == "art";
        int tile = HexAt(w.M, w.C.HexMeters, imp.At.X, imp.At.Z);
        if (imp.Unit >= 0 && HasUnit(w, imp.Unit))
        {
            UnitState t = Un(w, imp.Unit);
            float cover = t.Type == UnitType.Inf && w.M.Feat[t.Tile] == Feature.City ? 0.6f : 0;
            if (r.Kind == "rifle" && Hash01(r.Seq, 22) < 1 - 1 / (1 + cover)) Pin(t.Id, w.C.SuppNear);
            else
            {
                Hurt(r, t.Id, imp.Body, RoundDamage(r.Kind, t.Type, Hash01(r.Seq, 21)));
                if (r.Kind == "rifle" && t.Type == UnitType.Log && Hash01(r.Seq, 23) < 0.5f && field.Riders.TryGetValue(t.Id, out System.Collections.Generic.List<(int Unit, int Body)> aboard) && aboard.Count > 0)
                {
                    (int ru, int rb) = aboard[(int)(Hash01(r.Seq, 24) * 0.999f * aboard.Count)];
                    Hurt(r, ru, rb, RoundDamage("rifle", UnitType.Inf, Hash01(r.Seq, 21)));
                }
            }
            AddScar(w, t.Tile, r.Kind == "rifle" ? 0.01f : w.C.ScarHit);
            Degrade(w, t.Tile, r.Kind == "rifle" ? 0.0005f : w.C.HitVeg);
        }
        if (r.Kind == "rifle") continue;
        if (art)
        {
            AddScar(w, tile, w.C.ScarArt);
            foreach (int n in w.M.Nb[tile]) AddScar(w, n, w.C.ScarArtSplash);
            Degrade(w, tile, w.C.ArtVeg);
        }
        System.Collections.Generic.Dictionary<int, float> near = new System.Collections.Generic.Dictionary<int, float>(); // how close it was to each unit
        float shock = art ? 110 : 22;
        Vector3 burst = imp.At + new Vector3(0, 1.2f, 0);
        foreach (Hitbox h in field.Boxes)
        {
            if (h.Body == -3) continue; // a shield takes no blast
            if (h.Side == r.Side) continue;
            float d = Vector3.Distance(h.To, imp.At);
            if (d > shock) continue;
            if (!near.TryGetValue(h.Unit, out float n) || d < n) near[h.Unit] = d;
            if (d > 60 || h.Body == imp.Body && h.Unit == imp.Unit) continue;
            float dug = Math.Clamp(GroundY(w.M, w.C.HexMeters, h.To.X, h.To.Z) - h.To.Y, 0, 1);
            float hurt = BlastDamage(art, h.Kind, h.Stance, dug, d, Hash01(r.Seq * 1000 + (h.Body >= 0 ? h.Body : h.Unit), 27));
            if (hurt > 0 && h.Kind == UnitType.Player && Shielded(field.Boxes, h.Side, imp.At, h.To)) continue; // under a dome
            if (hurt > 0 && (d < 2 || SegObstacle(field.Obs, burst, h.To + new Vector3(0, EyeUp(h.Stance), 0)) < 0)) Hurt(r, h.Unit, h.Body, hurt);
        }
        foreach ((int unit, float d) in near)
        {
            Pin(unit, (art ? 0.35f : 0.15f) * (1 - d / shock));
            if (art && HasUnit(w, unit) && r.Hidden) Un(w, unit).LastUnseenArtT = w.T;
        }
    }
    foreach (((int s, int ti), float dmg) in acc)
    {
        if (!HasUnit(w, ti)) continue;
        ref UnitState t = ref Un(w, ti);
        if (HasUnit(w, s)) ApplyHit(w, ref Un(w, s), ref t, dmg);
        else
        {
            UnitState a = shooters[s];
            ApplyHit(w, ref a, ref t, dmg);
        }
    }
}
