// Rivers stop vehicles (bridges do not).
bool Drivable(WaterMap m, float x, float z) => m.W == 0 || !m.Blocked[HexAt(m, x, z)];
