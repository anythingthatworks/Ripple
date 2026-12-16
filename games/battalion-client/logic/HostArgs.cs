// How the host started this client: the player's name and, for playtesting, a bot role ("driver", "gunner", "rifle"; "" plays by hand), a kit to start with (--kit),
// and whether it plays in the UI test area (--ui-test 1: nobody shoots, everyone stands before Red's first line).
record HostArgs(string Name, string Bot, string Kit = "", bool UiTest = false);
