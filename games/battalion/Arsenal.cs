// The gunship's munitions and health: chin gun rounds, rockets and flares left; Hp (lost at 0, when LostAt is the battle time it went down, else -1);
// the off-map missile site's lock on it (LockT: seconds it has been tracked above the ceiling) and what its pilot hears: Lock 0 nothing, 1 the site's
// search radar has it, 2 a missile is coming, 3 a Gepard is shooting at it.
record Arsenal(int Chin, int Rockets, int Flares, float Hp, float LostAt = -1, float LockT = 0, int Lock = 0);
