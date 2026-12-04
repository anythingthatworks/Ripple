// Everything a round can hit right now: every living body, every player on foot, and the players' vehicle (not while down).
// The client's UnitsView uses the same shapes (SegHit) for the players' own rounds and to draw them (F3).
ImmutableArray<Hitbox> Hitboxes
{
    get
    {
        var all = ImmutableArray.CreateBuilder<Hitbox>();
        foreach (var (b, at) in Placed) if (at.Alive) all.Add(new Hitbox(b.Id, at.Platoon, at.Side, at.Kind, at.From, at.To, at.Yaw));
        foreach (var (e, p) in Pose)
        {
            if (p.Seat != 0 || (Combat.Has(e) && Combat[e].DownUntil >= 0)) continue;
            all.Add(new Hitbox(-1, e.Id, Side.Has(e) ? Side[e] : 0, UnitType.Player, p.Position, p.Position, p.Yaw));
        }
        foreach (var (e, v) in Vehicle)
        {
            if (Combat.Has(e) && Combat[e].DownUntil >= 0) continue;
            all.Add(new Hitbox(-1, e.Id, Side.Has(e) ? Side[e] : 0, UnitType.Ifv, v.Position, v.Position, v.Yaw));
        }
        return all.ToImmutable();
    }
}
