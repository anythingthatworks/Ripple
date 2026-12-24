// A flak gun of Red's, dug in where it stands (FlakSites; not a unit, the AI never moves it): its health, when it got the gunship in its sights
// (AirClock; -1: it has not), when it may fire again and how many shells it has fired. Its body is Placed as an "Art" with no platoon; its wreck is Wreck.
record FlakGun(Vector3 P, float Yaw, float Hp, float SeenAt = -1, float Next = 0, int Shots = 0, int Wreck = -1);
