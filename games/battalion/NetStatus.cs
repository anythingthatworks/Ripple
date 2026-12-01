NetStatusView NetStatus => new(SimTime, Winner, Economy.Select(e => new NetSideView(e.Supply, e.Prod, e.Kills, e.Losses, e.Caps, e.NextType)).ToImmutableArray(),
    Events.Take(8).ToImmutableArray());
