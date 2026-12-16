// The score, the winner and the latest events, replicated to every client.
[Output] NetStatusView NetStatus => new(SimTime, Winner, Sides.Select(s => new NetSideView(s.Kills, s.Losses, s.Caps)).ToImmutableArray(),
    Events.Take(12).Concat(PlayerNotes.Take(12)).OrderByDescending(EventTick).Take(8).ToImmutableArray());
