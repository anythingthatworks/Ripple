// A round: a bullet ("rifle"), a rocket ("rocket", at armour), a tank shell ("tank") or an artillery shell ("art"), fired by unit Shooter (From: how it was
// when the platoon fired, for the damage if it is gone when the round lands) from its body ShooterBody at unit Target (or,
// for artillery, hex ToTile). It waits while Age is below 0 (the platoon's rounds go off one by one), then ArmRound aims
// it; P and V in metres and m/s, falling under gravity. Share: its part of the volley's damage. Assault, Unseen and Hidden
// as in ComputeDamage and ArtFire. Held: how long it has waited past its time for a clear shot or for the turret to come round (FlyRounds). Reach: how far off (metres)
// a rifleman takes another target than his squad's when he cannot see that one.
record Round(long Seq, string Kind, int Side, int Shooter, FiredBy From, int ShooterBody, int Target, int ToTile, Vector3 P, Vector3 V,
    float Age, float Life, float Share, bool Assault, bool Unseen, bool Hidden, float Held = 0, float Reach = 0);
