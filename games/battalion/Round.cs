// A round: a bullet ("rifle", a machine gun's too), a rocket ("rocket", at armour), a tank shell ("tank") or an artillery shell ("art"), fired by unit Shooter (From: how it was
// when the platoon fired) from its body ShooterBody at unit Target (or, for artillery, hex ToTile). It waits while Age is below 0 (the platoon's rounds go off one by one), then ArmRound aims
// it; P and V in metres and m/s, falling under gravity. Unseen and Hidden as in FxRec. Held: how long it has waited past its time for a clear shot or for the turret to come round (FlyRounds). Reach: how far off (metres)
// a rifleman takes another target than his squad's when he cannot see that one. Burst: the rounds of one burst have the same (its first Seq) and go off the same way. Near: the last enemy unit it went close by (which it pins).
record Round(long Seq, string Kind, int Side, int Shooter, FiredBy From, int ShooterBody, int Target, int ToTile, Vector3 P, Vector3 V,
    float Age, float Life, bool Unseen, bool Hidden, float Held = 0, float Reach = 0, int Near = -1, long Burst = 0);
