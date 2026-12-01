// Trigger → response chain (AI v3 for combat units, the testbed's logistics tree for trucks). The first node that produces a
// plan wins; if none does, the unit keeps its plan. Planning triggers also choose a new objective.
string[] Responses(UnitType type, string trig) => (type, trig) switch
{
    (UnitType.Inf, "took damage") => ["recover", "withdraw", "dodge"],
    (UnitType.Tank, "took damage") => ["recover", "withdraw", "dodge", "attack"],
    (UnitType.Inf or UnitType.Tank, "sees new enemy") => ["withdraw", "attack"],
    (UnitType.Inf or UnitType.Tank, "saw friendly take damage" or "sees friendly that sees enemy") => ["attack"],
    (UnitType.Inf or UnitType.Tank, "objective complete" or "orders released") => ["recover", "supply", "attack", "objective"],
    (UnitType.Inf or UnitType.Tank or UnitType.Art, "spawned") => ["objective"],
    (UnitType.Art, "took damage") => ["recover", "scoot", "withdraw"],
    (UnitType.Art, "sees new enemy" or "saw friendly take damage" or "sees friendly that sees enemy") => ["counterbattery", "attack"],
    (UnitType.Art, "volleys fired") => ["scoot"],
    (UnitType.Art, "objective complete" or "orders released") => ["recover", "supply", "counterbattery", "attack", "objective"],
    (UnitType.Log, "took damage") => ["recover", "threat"],
    (UnitType.Log, "sees new enemy" or "saw friendly take damage") => ["threat"],
    (UnitType.Log, "objective complete" or "orders released") => ["recover", "orphan", "empty", "deliver", "standby"],
    (UnitType.Log, "spawned") => ["orphan", "empty", "deliver", "standby"],
    _ => [],
};
