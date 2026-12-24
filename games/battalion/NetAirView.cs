// The air war for clients: missiles in flight (position and velocity), flares burning, and the Gepards' latest bursts, and the flak guns' shells in flight.
record NetAirView(ImmutableArray<Missile> Missiles, ImmutableArray<Vector3> Flares, ImmutableArray<Flak> Flak, ImmutableArray<FlakShell> Shells);
