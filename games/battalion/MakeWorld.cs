// The battle as a phase works on it: units sorted by id, sides with their knowledge, the ground, and who stands where.
World MakeWorld(HexMap m, Config c, BattleState b, ImmutableArray<UnitState> units)
{
    UnitState[] us = units.OrderBy(u => u.Id).ToArray();
    int maxId = us.Length == 0 ? 0 : us[^1].Id;
    int[] ix = Enumerable.Repeat(-1, maxId + 1).ToArray();
    for (int i = 0; i < us.Length; i++) ix[us[i].Id] = i;
    int n = m.N;
    FacW[] facs = new FacW[2];
    for (int f = 0; f < 2; f++)
    {
        ThreatMap th = b.Threat.Length > f ? b.Threat[f] : null;
        facs[f] = new FacW
        {
            F = f,
            S = b.Sides.Length > f ? b.Sides[f] : new SideStats(),
            Contacts = (b.Contacts.Length > f ? b.Contacts[f] : ImmutableSortedDictionary<int, Contact>.Empty).ToBuilder(),
            VisCnt = b.Sight.Length > f ? b.Sight[f].ToArray() : new int[n],
            Th = th is null ? new float[n] : th.Th.ToArray(),
            ThLog = th is null ? new float[n] : th.Log.ToArray(),
            Fr = th is null ? new float[n] : th.Fr.ToArray(),
            En = th is null ? new float[n] : th.En.ToArray(),
            Pin = (b.Pins.Length > f ? b.Pins[f] : ImmutableSortedDictionary<int, float>.Empty).ToBuilder(),
            Base = m.Entries[f][m.Entries[f].Length / 2],
        };
    }
    World w = new World
    {
        M = m, C = c, T = b.T, U = us, Ix = ix, F = facs,
        Forest = b.Forest.Length == n ? b.Forest.ToArray() : m.Forest.ToArray(),
        Scar = b.Scar.Length == n ? b.Scar.ToArray() : new float[n],
        Trench = b.Trench.Length == n ? b.Trench.ToArray() : new byte[n],
        Wreck = b.Wreck.Length == n ? b.Wreck.ToArray() : new byte[n],
        VegHP = b.VegHP.Length == n ? b.VegHP.ToArray() : Enumerable.Repeat(1f, n).ToArray(),
        Shattered = b.Shattered.Length == n ? b.Shattered.ToArray() : new bool[n],
        Owner = b.Owner.Length == n ? b.Owner.ToArray() : Enumerable.Repeat(-1, n).ToArray(),
        CapF = b.CapF.Length == n ? b.CapF.ToArray() : Enumerable.Repeat(-1, n).ToArray(),
        CapT = b.CapT.Length == n ? b.CapT.ToArray() : new float[n],
        Occ = new int[n], OccMask = new byte[n], OccMaskL = new byte[n],
        Territory = b.Territory,
        Winner = b.Winner,
        Fx = ImmutableArray.CreateBuilder<FxRec>(),
        Log = ImmutableArray.CreateBuilder<string>(),
        Spawns = ImmutableArray.CreateBuilder<SpawnReq>(),
    };
    RebuildOcc(w);
    return w;
}
