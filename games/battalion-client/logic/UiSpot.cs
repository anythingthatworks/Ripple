// The UI test area (laid out by the server by the start): the bots stand in a line across it, its Red men 70 m north of them.
Place UiSpot(ServerView s, float at) => s.UiX == 0 ? StartPlace(s, at) : new Place(at, s.UiX + (s.MyId % 8) * 4 - 14, s.UiZ + 2);
