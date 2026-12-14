// The strategy layer with its towns, factories and oil fields belonging to whoever holds them now (Owner: the side with most of
// their hexes), not whose territory they stand in.
StrategyMap LiveStrategy
{
    get
    {
        StrategyMap s = Strategy;
        HexMap m = Map;
        if (Owner.Length != m.N) return s;
        return s with { Nodes = s.Nodes.Select(p =>
        {
            if (p.Obj < 0 || p.Kind is not ("town" or "factory" or "oil")) return p;
            int blue = m.Objs[p.Obj].Tiles.Count(t => Owner[t] == 0), red = m.Objs[p.Obj].Tiles.Count(t => Owner[t] == 1);
            return blue == red ? p : p with { Owner = blue > red ? 0 : 1 };
        }).ToImmutableArray() };
    }
}
