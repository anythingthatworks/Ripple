HexMap Map
{
    get
    {
        HexMap m = GenerateMap(MapSeed, MapSettings);
        return m with { Heights = GroundHeights(m, Settings.HexMeters) };
    }
}
