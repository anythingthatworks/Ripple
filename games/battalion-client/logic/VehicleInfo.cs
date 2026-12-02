// The players' IFV as the server sees it (Yaw clockwise from north, the server's convention); Driver and Gunner are client ids.
record VehicleInfo(bool Exists, int Id, Vector3 Position, float Yaw, float Health, bool Down, int Driver, int Gunner);
