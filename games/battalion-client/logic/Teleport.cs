// Where to put the player's body: the latest of respawning, a new map, getting out of the IFV, arriving in the UI test area, and falling off the map.
[Output] Place Teleport => new[] { RespawnPlace, SpawnPlace, ExitPlace, UiPlace, FallPlace }.MaxBy(p => p.At);
