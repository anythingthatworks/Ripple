// Strength rebuilds only near these: owned factories for tanks and artillery, owned cities for infantry and trucks (entry roads count as both).
int[] RecoverSites(World w, UnitState u)
{
    bool veh = u.Type == UnitType.Tank || u.Type == UnitType.Art || u.Type == UnitType.Ifv;
    ImmutableArray<int>.Builder a = ImmutableArray.CreateBuilder<int>();
    a.AddRange(OwnEntries(w, u.Side));
    foreach (int p in w.M.Pois)
        if (w.Owner[p] == u.Side && (veh ? w.M.Feat[p] == Feature.Factory : w.M.Feat[p] == Feature.City)) a.Add(p);
    return a.ToArray();
}
