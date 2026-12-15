// How the host started this client: the player's name and, for playtesting, a bot role ("driver", "gunner", "rifle"; "" plays by hand), and a kit to start with (--kit).
record HostArgs(string Name, string Bot, string Kit = "");
