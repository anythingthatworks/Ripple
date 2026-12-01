// Something for clients to show: a direct-fire shot (unit From at unit To) or an artillery volley (From at hex ToTile).
record FxRec(float T, string Kind, int From, int To, int ToTile, int Side);
