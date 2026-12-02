string SideLine(ImmutableArray<SideInfo> sides, int i, string name) => i < sides.Length
    ? $"{name}: kills {sides[i].Kills} losses {sides[i].Losses} captures {sides[i].Caps} supply {sides[i].Supply:0}  ({sides[i].Platoons} platoons)" : "";
