// A man of the practice areas by the start, not a unit (Red's AI never hears of him): in the killhouse ("kill") he stands in his room, turns to a player he
// sees inside and fires at him, falls when shot (his body lies there as Corpse) and is back when nobody is inside; in the UI area ("ui") he only stands
// there to be spotted, pinged and lased, and nothing hurts him.
record DrillMan(string Site, Vector3 Home, float Yaw, float Hp, float DeadAt, float SeenAt, float NextShot, int Corpse = -1, int Seed = 0);
