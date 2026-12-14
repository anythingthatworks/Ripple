// What the event log calls a unit: its type and its call sign (Inf 3B, assaulters 12A, truck 4).
string UnitName(UnitState u) => IsPlayerT(u.Type) ? (u.Type == UnitType.Player ? "player" : "players' IFV")
    : $"{(u.Assaulter ? "assaulters" : u.Type == UnitType.Log ? "truck" : u.Type.ToString())} {u.Call}";
