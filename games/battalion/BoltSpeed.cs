// How fast a bolt flies (m/s): a rifle's or machine gun's 120 (slow glowing bolts you see coming and dodge, as in Helldivers or Battlefront), a heavy gun's 300.
float BoltSpeed(string kind) => kind == "tank" ? 300 : 120;
