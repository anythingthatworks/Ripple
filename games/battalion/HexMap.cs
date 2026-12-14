// The generated battlefield: an odd-r offset hex grid (pointy top) with cube coordinates for the math. Static for a battle;
// what fighting changes (forests shot away, ownership, battle damage) lives in Ground.
record HexMap(int W, int H, int N, ImmutableArray<int> Cx, ImmutableArray<int> Cz, ImmutableArray<int> Col, ImmutableArray<int> Row,
    ImmutableArray<ImmutableArray<int>> Nb, ImmutableArray<byte> Elev, ImmutableArray<bool> Forest, ImmutableArray<bool> River,
    ImmutableArray<bool> Lake, ImmutableArray<bool> Bridge, ImmutableArray<bool> Road, ImmutableArray<Feature> Feat,
    ImmutableHashSet<long> RoadEdges, ImmutableArray<ImmutableArray<int>> Entries, ImmutableArray<int> Pois,
    ImmutableArray<Objective> Objs, ImmutableArray<int> ObjAt, float LevelMeters = 9, float HillMeters = 0, int Seed = 0)
{
    // The ground height at every corner of the 5 m cells clients draw (GroundHeights); clients work it out themselves.
    [System.Text.Json.Serialization.JsonIgnore] public ImmutableArray<float> Heights { get; init; } = ImmutableArray<float>.Empty;
}
