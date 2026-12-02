// Where this client's player starts: beside the others at the start road.
Place StartPlace(ServerView s, float at) => new(at, s.StartX - 6 + (s.MyId % 4) * 3, s.StartZ + 8);
