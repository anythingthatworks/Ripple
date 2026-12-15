// Where the gunship waits at the start, and comes back to be loaded and repaired (Config.ResupplyRadius around it), and where a new one comes when it is lost.
Vector2 CraftHome(HexMap m, float hm) => HexCenter(m, hm, StartTile(m)) + new Vector2(-18, 4);
