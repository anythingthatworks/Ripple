// Everything a round can hit right now: every living body (but not men on a truck: what hits the truck may hit them, LandImpacts), every player on foot (standing, crouching or prone as he reports; lying down when downed), and the players' vehicle (not while down).
// The client's UnitsView uses the same shapes (SegHit) for the players' own rounds and to draw them (F3).
ImmutableArray<Hitbox> Hitboxes
{
    get
    {
        ImmutableArray<Hitbox>.Builder all = ImmutableArray.CreateBuilder<Hitbox>();
        foreach ((Entity b, BodyAt at) in Placed) if (at.Alive && at.Ride < 0) all.Add(new Hitbox(b.Id, at.Platoon, at.Side, at.Kind, at.From, at.To, at.Yaw, at.Stance, at.Arms, at.Turret, at.Gun));
        foreach ((Entity e, PlayerPose p) in Pose)
        {
            if (p.Seat != 0 || (Combat.Has(e) && Combat[e].DownUntil >= 0)) continue;
            bool prone = Combat.Has(e) && Combat[e].BleedUntil >= 0; // downed: lying down
            all.Add(new Hitbox(-1, e.Id, Side.Has(e) ? Side[e] : 0, UnitType.Player, p.Position, p.Position, p.Yaw, prone ? 2 : p.Stance));
            // a shield bearer's shield (Body -3): it stops rounds, his and those of whoever is behind it (not while he is down)
            if (!prone && p.Stance < 2 && Kit.Has(e) && Kit[e] == "shield") all.Add(new Hitbox(-3, e.Id, Side.Has(e) ? Side[e] : 0, UnitType.Player, p.Position, p.Position, p.Yaw));
        }
        foreach ((Entity e, VehicleState v) in Vehicle)
        {
            if (Combat.Has(e) && Combat[e].DownUntil >= 0) continue;
            all.Add(new Hitbox(-1, e.Id, Side.Has(e) ? Side[e] : 0, UnitType.Ifv, v.Position, v.Position, v.Yaw));
        }
        return all.ToImmutable();
    }
}
