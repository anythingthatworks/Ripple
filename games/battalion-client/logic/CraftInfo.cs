// The players' dropship as the server sees it (Godot's yaw); Pilot, GunL and GunR are client ids (-1: free).
record CraftInfo(bool Exists, int Id, Vector3 Position, float Yaw, int Pilot, int GunL, int GunR);
