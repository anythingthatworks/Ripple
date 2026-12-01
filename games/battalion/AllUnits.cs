// Every unit as one value each, sorted by id: what the phases work on.
ImmutableArray<UnitState> AllUnits => Units.Select(x => x.Value).OrderBy(u => u.Id).ToImmutableArray();
