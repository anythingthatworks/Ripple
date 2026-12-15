// The playtest's mission (Config.Mission): where the great gun stands (Gun, a hex), the way the players come from (Toward, clockwise from north, from the gun), and the hexes
// its defenders hold, outermost first (Posts) and in which line each stands (Line: 0 the outposts, 1 the outer trench line, 2 the inner, 3 at the gun).
record Mission(int Gun, float Toward, ImmutableArray<int> Posts, ImmutableArray<int> Line);
