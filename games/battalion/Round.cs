// A round in flight: a bullet ("rifle"), a tank shell ("tank") or an artillery shell ("art"), fired by unit Shooter (From: how
// it was when it fired, for the damage if it is gone when the round lands) at unit Target. P and V in metres and m/s; it
// falls under gravity. Share: its part of the volley's damage. Assault, Unseen and Hidden as in ComputeDamage and ArtFire.
record Round(long Seq, string Kind, int Side, int Shooter, UnitState From, int Target, Vector3 P, Vector3 V, float Age, float Life,
    float Share, bool Assault, bool Unseen, bool Hidden);
