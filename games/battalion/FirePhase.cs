// Trucks overrun, reported player hits land, the rounds that hit since the last fire phase do their damage, then every AI
// unit fires: infantry and tanks direct, artillery indirect (as rounds, LaunchRounds). Units answer what hit them and the
// ammo they used (DecidePhase). Returns the health hit bodies lost.
ImmutableArray<(int Body, float Hp)> FirePhase(World w, ImmutableArray<PlayerShot> shots, long done, ImmutableArray<Impact> impacts, long impactsDone, Func<UnitState, UnitState, bool> canHit)
{
    RebuildOcc(w);
    OverrunLogistics(w);
    foreach (PlayerShot s in shots) if (s.Seq > done) PlayerHit(w, s.Shooter, s.Target, s.Damage, s.Cannon);
    ImmutableArray<(int Body, float Hp)> hp = LandImpacts(w, impacts, impactsDone);
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive) continue;
        if (u.Type is UnitType.Inf or UnitType.Tank) DirectFire(w, ref u, canHit);
        else if (u.Type == UnitType.Art) ArtFire(w, ref u);
    }
    DecidePhase(w);
    return hp;
}
