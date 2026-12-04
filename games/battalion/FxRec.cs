// A shot a fire phase decided on, which LaunchRounds turns into rounds: direct fire (unit From at unit To) or an artillery
// volley (From at hex ToTile). Assault: infantry assaulting at close range; Unseen: at a target the battery cannot see;
// Hidden: the battery is unseen by the enemy (those it hits learn that artillery they cannot see is on them).
record FxRec(float T, string Kind, int From, int To, int ToTile, int Side, bool Assault, bool Unseen, bool Hidden);
