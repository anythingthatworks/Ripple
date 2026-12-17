// A hit a player reported: Seq orders them; Shooter is the player (or vehicle) unit, Target the unit hit (Body: which of its bodies, or -1), Cannon: the vehicle gun (rifles do nothing to armour).
// Aboard: the gunship's crew are not on the battlefield (not among the phases' units), so the shot carries the shooter as he is (Aboard), to stand in for him.
record PlayerShot(long Seq, int Shooter, int Target, int Body, float Damage, bool Cannon, float T, UnitState? Aboard = null);
