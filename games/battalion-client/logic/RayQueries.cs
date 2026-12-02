// Rays for the host to cast this frame; the answers come back in Rays.
[Output] ImmutableArray<RayQuery> RayQueries => ShotQueries.Length + BotQueries.Length == 0 ? ImmutableArray<RayQuery>.Empty : [.. ShotQueries, .. BotQueries];
