// Where a side resupplies: its entry roads and the cities it owns.
int[] DepotsOf(World w, int f)
{
    ImmutableArray<int>.Builder a = ImmutableArray.CreateBuilder<int>();
    a.AddRange(OwnEntries(w, f));
    foreach (int p in w.M.Pois) if (w.M.Feat[p] == Feature.City && w.Owner[p] == f) a.Add(p);
    return a.ToArray();
}
