// A bolt a killhouse man fired (for clients to draw flying, at 120 m/s): when, from his rifle to as far as it goes (cut short where it hit, once
// Done), whether it hit, at whom he fired (Target, a player's entity) and when it reaches where he aimed (Arrive): whether it hits is settled then,
// by where the player is by that time (he can dodge it) and whether a force field is in the way.
record DrillShot(float T, Vector3 From, Vector3 To, bool Hit, int Target = -1, float Arrive = -1, bool Done = true);
