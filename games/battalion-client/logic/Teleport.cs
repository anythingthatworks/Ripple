// Where to put the player's body: the latest of respawning, a new map, getting out of the IFV, and arriving in the UI test area.
[Output] Place Teleport => new[] { RespawnPlace, SpawnPlace, ExitPlace, UiPlace }.MaxBy(p => p.At);
