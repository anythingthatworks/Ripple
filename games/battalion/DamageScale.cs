// Platoon damage scaled to a single body: one soldier is a ninth of an infantry squad, one vehicle a quarter of a tank platoon.
float DamageScale(UnitType t) => t switch { UnitType.Player => 9, UnitType.Ifv => 4, _ => 1 };
