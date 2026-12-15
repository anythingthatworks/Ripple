// The air war for clients: missiles in flight (position and velocity), flares burning, and the Gepards' latest bursts.
record NetAirView(ImmutableArray<Missile> Missiles, ImmutableArray<Vector3> Flares, ImmutableArray<Flak> Flak);
