// Something a round can hit, as drawn: one body of a platoon (Body: its entity), a player on foot or the players' vehicle
// (Body -1). It moves from From to To over the AI tick (clients draw it sliding the same way); Yaw is clockwise from north.
// Stance, Arms, Turret, Gun: see BodyAt.
record Hitbox(int Body, int Unit, int Side, UnitType Kind, Vector3 From, Vector3 To, float Yaw, int Stance = 0, Arms Arms = Arms.Rifle, float Turret = 0, float Gun = 0);
