// The fire phase's shots become rounds waiting to go off: a burst (TypeCfg.Burst rounds) per living body of the firing platoon, the
// first at random within a second or so, so a platoon fires raggedly, not as one. The rounds of a body share its part of the volley's damage.
// An infantry squad's rocket man (BodyAt.Rocket) fires one rocket at armour instead, worth half the volley. A tank fires one shell, and at
// soft targets a burst from its machine gun with it, worth as much as the shell.
ImmutableArray<Round> LaunchRounds(World w, ImmutableArray<Hitbox> boxes, long seq)
{
    ImmutableArray<Round>.Builder rounds = ImmutableArray.CreateBuilder<Round>();
    foreach (FxRec s in w.Fx)
    {
        if (!HasUnit(w, s.From)) continue;
        FiredBy shooter = new FiredBy(w.U[w.Ix[s.From]]);
        UnitType type = shooter.Unit.Type;
        TypeCfg tc = Tc(w, type);
        System.Collections.Generic.List<Hitbox> guns = boxes.Where(h => h.Unit == s.From && h.Body >= 0).ToList();
        bool armour = HasUnit(w, s.To) && Tc(w, Un(w, s.To).Type).Hard;
        int rocketBody = type == UnitType.Inf && armour && guns.FirstOrDefault(h => h.Rocket) is { } launcher ? launcher.Body : -1;
        float reach = (tc.Range + w.C.HeightRangeBonus) * w.C.HexMeters;
        // how late a body starts, and the time between its rounds (seconds)
        (float late, float apart) = type switch { UnitType.Art => (1.5f, 1.2f), UnitType.Tank => (0.8f, 0.14f), _ => (0.9f, 0.13f) };
        void Fire(Hitbox h, string kind, float share, int count, float after)
        {
            float start = after + Hash01(seq + 1, 9) * late;
            for (int i = 0; i < count; i++)
                rounds.Add(new Round(++seq, kind, s.Side, s.From, shooter, h.Body, s.To, s.ToTile, Vector3.Zero, Vector3.Zero,
                    -(start + i * apart), 0, share / count, s.Assault, s.Unseen, s.Hidden, 0, reach));
        }
        foreach (Hitbox h in guns)
        {
            float share = 1f / guns.Count;
            if (type == UnitType.Art) Fire(h, "art", share, tc.Burst, 0);
            else if (type == UnitType.Tank)
            {
                Fire(h, "tank", armour ? share : share / 2, 1, 0);
                if (!armour) Fire(h, "rifle", share / 2, tc.Burst, 0.5f);
            }
            else if (h.Body == rocketBody) Fire(h, "rocket", guns.Count == 1 ? 1 : 0.5f, 1, 0);
            else Fire(h, "rifle", rocketBody < 0 ? share : 0.5f / (guns.Count - 1), tc.Burst, 0);
        }
    }
    return rounds.ToImmutable();
}
