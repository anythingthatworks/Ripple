// Where to put the player's body: the latest of respawning, a new map, and getting out of the IFV.
[Output] Place Teleport => new[] { RespawnPlace, SpawnPlace, ExitPlace }.MaxBy(p => p.At);
