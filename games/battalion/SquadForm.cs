// How an infantry squad is laid out on the ground now: on the march loosely around its hex (Mode 0), in a fight in a line facing Yaw (1), or in the trench on hex Tile (2). The
// layout never turns: men keep the stations they have (Station) until it is another one, then each takes the nearest. Foe: where the enemy was when it was last worked out whether
// they can fire from the trench (Works).
record SquadForm(int Mode, float Yaw, int Tile, Vector2 Foe, bool Works);
