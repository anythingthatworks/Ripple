// Trigger → response chain (combat units; trucks run the logistics tree). The first node that produces a plan wins; if none
// does, the unit keeps its plan. Planning triggers (IsPlanning) also choose a new objective.
//   sees new enemy: stop and open fire (engage), or close in if it is out of reach (attack)
//   took damage: retreat under HurtBelow strength, withdraw when badly outnumbered (BreakOdds)
//   shelled: get out from under the artillery (dodge; a battery shoots and scoots)
//   used ammo: retreat to resupply under DryBelow supply (a battery also scoots after ScootAfter volleys)
string[] Responses(UnitType type, string trig) => (type, trig) switch
{
    (UnitType.Inf or UnitType.Tank, "sees new enemy") => ["engage", "attack"],
    (UnitType.Inf or UnitType.Tank, "took damage") => ["retreat", "withdraw"],
    (UnitType.Inf or UnitType.Tank, "shelled") => ["dodge"],
    (UnitType.Inf or UnitType.Tank, "used ammo") => ["resupply"],
    (UnitType.Inf or UnitType.Tank, "saw friendly take damage" or "sees friendly that sees enemy") => ["attack"],
    (UnitType.Inf or UnitType.Tank, "spawned") => ["objective"],
    (UnitType.Inf or UnitType.Tank, _) when IsPlanning(trig) => ["retreat", "resupply", "attack", "objective"],
    (UnitType.Art, "sees new enemy" or "saw friendly take damage" or "sees friendly that sees enemy") => ["counterbattery", "attack"],
    (UnitType.Art, "took damage") => ["retreat", "withdraw"],
    (UnitType.Art, "shelled") => ["scoot"],
    (UnitType.Art, "used ammo") => ["resupply", "scoot"],
    (UnitType.Art, "spawned") => ["objective"],
    (UnitType.Art, _) when IsPlanning(trig) => ["retreat", "resupply", "counterbattery", "attack", "objective"],
    (UnitType.Log, "took damage") => ["retreat", "threat"],
    (UnitType.Log, "sees new enemy" or "saw friendly take damage") => ["threat"],
    (UnitType.Log, "spawned") => ["orphan", "empty", "deliver", "standby"],
    (UnitType.Log, _) when IsPlanning(trig) => ["retreat", "orphan", "empty", "deliver", "standby"],
    _ => [],
};
