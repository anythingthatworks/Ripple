// The players' dropship as the server sees it (Godot's yaw); Pilot, GunL and GunR are client ids (-1: free).
// Its stores (chin rounds, rockets, flares), health, the threat its pilot hears (Lock: 1 the missile site's radar, 2 a missile coming, 3 a Gepard
// shooting), whether it is lost (a new one comes), whether it is being loaded and repaired at home, and who has the chin gun.
record CraftInfo(bool Exists, int Id, Vector3 Position, float Yaw, int Pilot, int GunL, int GunR, int Chin = 0, int Rockets = 0, int Flares = 0,
    float Hp = 100, int Lock = 0, bool Lost = false, bool Loading = false, int ChinGunner = -1);
