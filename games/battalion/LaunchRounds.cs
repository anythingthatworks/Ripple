// The fire phase's shots become rounds waiting to go off, raggedly, at the pace real weapons fire aimed.
//  An infantry squad's shot is four seconds of fire: its machine gunner (the first of its men left) fires a burst of 8, and every rifleman three aimed rounds
//  (45 a minute) when they fire heavily, else a third of them in turn (15 a minute each). Pinned men mostly keep their heads down.
//  A rocket comes from the man with the launcher (BodyAt.Rocket). A tank fires its main gun when the shot is heavy, and at soft targets ten rounds
//  of its machine gun. A battery's fire mission is TypeCfg.Burst shells a gun, a quarter of a minute apart.
ImmutableArray<Round> LaunchRounds(World w, ImmutableArray<Hitbox> boxes, long seq)
{
    ImmutableArray<Round>.Builder rounds = ImmutableArray.CreateBuilder<Round>();
    foreach (FxRec s in w.Fx)
    {
        if (!HasUnit(w, s.From)) continue;
        FiredBy shooter = new FiredBy(w.U[w.Ix[s.From]]);
        UnitState u = shooter.Unit;
        TypeCfg tc = Tc(w, u.Type);
        System.Collections.Generic.List<Hitbox> guns = boxes.Where(h => h.Unit == s.From && h.Body >= 0).OrderBy(h => h.Body).ToList();
        float reach = (tc.Range + w.C.HeightRangeBonus) * w.C.HexMeters;
        void Fire(Hitbox h, string kind, int count, float after, float late, float apart)
        {
            float start = after + Hash01(seq + 1, 9) * late;
            for (int i = 0; i < count; i++)
                rounds.Add(new Round(++seq, kind, s.Side, s.From, shooter, h.Body, s.To, s.ToTile, Vector3.Zero, Vector3.Zero, -(start + i * apart), 0, s.Unseen, s.Hidden, 0, reach));
        }
        for (int k = 0; k < guns.Count; k++)
        {
            Hitbox h = guns[k];
            if (u.Type == UnitType.Art) Fire(h, "art", tc.Burst, 0, 1.5f, 15);
            else if (s.Kind == "rocket") { if (h.Rocket) Fire(h, "rocket", 1, 0, 1.5f, 0); }
            else if (u.Type == UnitType.Tank)
            {
                if (s.Heavy) Fire(h, "tank", 1, 0, 0.8f, 0);
                if (HasUnit(w, s.To) && !Tc(w, Un(w, s.To).Type).Hard) Fire(h, "rifle", 10, 0.6f, 1, 0.09f);
            }
            else if (u.Supp > 0.5f && Hash01(seq + h.Body, 11) < u.Supp - 0.2f) continue;
            else if (k == 0 && guns.Count > 1) Fire(h, "rifle", 8, 0, 1.5f, 0.08f);
            else if (s.Heavy || (k + u.Volleys) % 3 == 0) Fire(h, "rifle", 3, 0, 2.4f, 0.45f);
        }
    }
    return rounds.ToImmutable();
}
