// Trucks overrun, reported player hits land, the rounds that hit since the last fire phase do their damage, then every AI
// unit fires: infantry and tanks direct, artillery indirect (as rounds, LaunchRounds). Returns the health hit bodies lost.
ImmutableArray<(int Body, float Hp)> FirePhase(World w, ImmutableArray<PlayerShot> shots, long done, ImmutableArray<Impact> impacts, long impactsDone)
{
    RebuildOcc(w);
    OverrunLogistics(w);
    foreach (var s in shots) if (s.Seq > done) PlayerHit(w, s.Shooter, s.Target, s.Damage, s.Cannon);
    var hp = LandImpacts(w, impacts, impactsDone);
    for (var i = 0; i < w.U.Length; i++)
    {
        ref var u = ref w.U[i];
        if (!u.Alive) continue;
        if (u.Type is UnitType.Inf or UnitType.Tank) DirectFire(w, ref u);
        else if (u.Type == UnitType.Art) ArtFire(w, ref u);
    }
    return hp;
}
