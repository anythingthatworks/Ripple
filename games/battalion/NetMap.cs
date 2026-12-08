// The battlefield, replicated to every client.
[Output] NetMapView NetMap => new(Map.W, Map.H, Settings.HexMeters, Map.Elev, Forest.Length == Map.N ? Forest : Map.Forest, Map.River, Map.Lake, Map.Bridge,
    Map.Road, Map.Feat, Map.RoadEdges.Order().SelectMany(k => new[] { (int)(k / Map.N), (int)(k % Map.N) }).ToImmutableArray(),
    [.. Map.Entries[0], .. Map.Entries[1]], HexCenter(Map, Settings.HexMeters, StartTile(Map)).X, HexCenter(Map, Settings.HexMeters, StartTile(Map)).Y, MapSeed, Map.LevelMeters, Map.HillMeters);
