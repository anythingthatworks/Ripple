// How fast a bolt flies (m/s): a rifle's 220, a heavy gun's 300. Players' own bolts are as fast (the client's Weapons).
float BoltSpeed(string kind) => kind == "tank" ? 300 : 220;
