// A unit's exact position as a blend of hex centres: its hex, or between its hex and the next at Prog.
(int A, float WA, int B, float WB) PosW(UnitState u) =>
    u.NextTile >= 0 && u.Prog > 0 ? (u.Tile, 1 - Math.Clamp(u.Prog, 0, 1), u.NextTile, Math.Clamp(u.Prog, 0, 1)) : (u.Tile, 1, -1, 0);
