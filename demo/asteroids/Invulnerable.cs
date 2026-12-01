// A ship is invulnerable for a while after it spawns.
bool Invulnerable(in float ShieldUntil) => Time < ShieldUntil;
