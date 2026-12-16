// Rays for the host to cast this frame; the answers come back in Rays.
[Output] ImmutableArray<RayQuery> RayQueries => ShotQueries.Length + BotQueries.Length + LaserQueries.Length + SnapQueries.Length + SpotQueries.Length + AimQueries.Length == 0 ? ImmutableArray<RayQuery>.Empty
    : [.. ShotQueries, .. BotQueries, .. LaserQueries, .. SnapQueries, .. SpotQueries, .. AimQueries];
