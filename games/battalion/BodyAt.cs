// Where a body is: it slides From → To over an AI tick (To is where it is now), turning from FromYaw to Yaw (clockwise from
// north). Kept for every living body so bodies move on their own, at their own speed, instead of being placed in formation each
// tick. Stance (soldiers): 0 standing, 1 crouching, 2 prone. Rocket: it carries its squad's rocket launcher. Turret: which
// way a tank's or SPG's turret points (clockwise from north, whatever the hull does); Gun: its barrel's elevation (radians).
// Ride: the truck (body) a soldier sits on (-1: none), on seat Seat of its benches; he is where the truck is.
record BodyAt(Vector3 From, Vector3 To, float FromYaw, float Yaw, bool Alive, int Platoon, UnitType Kind, int Side, int Stance, bool Rocket, float Turret, float Gun, int Ride = -1, int Seat = 0);
