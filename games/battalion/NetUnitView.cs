// A platoon as clients may show it: where, how strong, and what it is doing and why; Call, Assaulter: see MindState.
record NetUnitView(UnitType Kind, int Side, float X, float Z, float Strength, float Supply, string Plan, string Node, string Why, string Trigger, string Call, bool Assaulter);
