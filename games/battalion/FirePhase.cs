// Trucks overrun, reported player hits land, the rounds that hit or went by since the last fire phase do what they do, then every AI
// unit fires: infantry and tanks direct, artillery indirect (as rounds, LaunchRounds). Units answer what hit them and the
// ammo they used (DecidePhase). What the bodies lost is taken off field.Hp.
void FirePhase(World w, FireField field, ImmutableArray<PlayerShot> shots, long done, ImmutableArray<Impact> impacts, long impactsDone, Func<UnitState, UnitState, bool, bool> canHit)
{
    RebuildOcc(w);
    OverrunLogistics(w);
    foreach (PlayerShot s in shots) if (s.Seq > done) PlayerHit(w, field, s);
    LandImpacts(w, field, impacts, impactsDone);
    for (int i = 0; i < w.U.Length; i++)
    {
        ref UnitState u = ref w.U[i];
        if (!u.Alive || u.Ride >= 0) continue;
        if (u.Type is UnitType.Inf or UnitType.Tank) DirectFire(w, ref u, canHit);
        else if (u.Type == UnitType.Art) ArtFire(w, ref u);
    }
    DecidePhase(w);
}
