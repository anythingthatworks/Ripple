string SideLine(ImmutableArray<SideInfo> sides, int i, string name) => i < sides.Length
    ? $"{name}: kills {sides[i].Kills} losses {sides[i].Losses} captures {sides[i].Caps}  ({sides[i].Platoons} squads)" : "";
