// Trucks overrun, reported player hits land, then every AI unit fires: infantry and tanks direct, artillery indirect.
void FirePhase(World w, ImmutableArray<PlayerShot> shots, long done)
{
    RebuildOcc(w);
    OverrunLogistics(w);
    foreach (var s in shots) if (s.Seq > done) PlayerHit(w, s.Shooter, s.Target, s.Damage, s.Cannon);
    for (var i = 0; i < w.U.Length; i++)
    {
        ref var u = ref w.U[i];
        if (!u.Alive) continue;
        if (u.Type is UnitType.Inf or UnitType.Tank) DirectFire(w, ref u);
        else if (u.Type == UnitType.Art) ArtFire(w, ref u);
    }
}
