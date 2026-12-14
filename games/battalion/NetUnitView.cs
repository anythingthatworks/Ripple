// A platoon as clients may show it: where, how strong, and what it is doing and why; Call, Assaulter: see MindState.
// Shots: how many times it can still fire (MaxShots with full supply); Cargo: what a truck carries, of CargoMax (CargoMax 0: not a truck); Ride: the truck unit it rides (-1: on foot).
record NetUnitView(UnitType Kind, int Side, float X, float Z, float Strength, float Supply, string Plan, string Node, string Why, string Trigger, string Call, bool Assaulter,
    int Shots, int MaxShots, float Cargo, float CargoMax, int Ride = -1);
