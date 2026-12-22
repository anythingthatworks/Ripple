// The streets of the towns: every line between the centres of two neighbouring town hexes, and every main road with a town hex at either end
// (the main roads run between hex centres too, so the streets join them). Each as (A, B), A < B, in order. The client's Terrain does the same.
ImmutableArray<(int A, int B)> TownStreets(HexMap m)
{
    System.Collections.Generic.SortedSet<long> keys = new System.Collections.Generic.SortedSet<long>();
    for (int t = 0; t < m.N; t++)
    {
        if (m.Feat[t] != Feature.City) continue;
        foreach (int n in m.Nb[t])
        {
            long k = (long)Math.Min(t, n) * m.N + Math.Max(t, n);
            if (m.Feat[n] == Feature.City || m.RoadEdges.Contains(k)) keys.Add(k);
        }
    }
    return keys.Select(k => ((int)(k / m.N), (int)(k % m.N))).ToImmutableArray();
}
