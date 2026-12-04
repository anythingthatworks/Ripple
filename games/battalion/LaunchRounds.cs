// The fire phase's shots become rounds waiting to go off: one per living body of the firing platoon, each its share of the
// volley, going off at random over the next 1.5 s (2.5 s for tanks, 3 s for guns) so a platoon fires raggedly, not as one.
ImmutableArray<Round> LaunchRounds(World w, ImmutableArray<Hitbox> boxes, long seq)
{
    var rounds = ImmutableArray.CreateBuilder<Round>();
    foreach (var s in w.Fx)
    {
        if (!HasUnit(w, s.From)) continue;
        var shooter = w.U[w.Ix[s.From]];
        var guns = boxes.Where(h => h.Unit == s.From && h.Body >= 0).ToList();
        var kind = s.Kind == "art" ? "art" : shooter.Type == UnitType.Tank ? "tank" : "rifle";
        var spread = kind == "art" ? 3f : kind == "tank" ? 2.5f : 1.5f;
        foreach (var h in guns)
        {
            var id = ++seq;
            rounds.Add(new Round(id, kind, s.Side, s.From, shooter, h.Body, s.To, s.ToTile, Vector3.Zero, Vector3.Zero,
                -Hash01(id, 9) * spread, 0, 1f / guns.Count, s.Assault, s.Unseen, s.Hidden));
        }
    }
    return rounds.ToImmutable();
}
