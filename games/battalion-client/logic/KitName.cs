// What a kit is called on the helmet.
string KitName(string kit) => kit switch { "mg" => "MACHINE GUNNER", "at" => "ANTI-TANK", "medic" => "MEDIC", "leader" => "SQUAD LEADER", "shield" => "SHIELD", "sniper" => "SNIPER", _ => "RIFLEMAN" };
