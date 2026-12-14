WoundsState WoundsOf(UnitState u) => new WoundsState
{
    LastHitT = u.LastHitT, LastHitBy = u.LastHitBy, LastUnseenArtT = u.LastUnseenArtT, LastRelocateT = u.LastRelocateT, AbandonTile = u.AbandonTile,
    AbandonT = u.AbandonT, Hits = u.Hits, Kills = u.Kills, Fit = u.Fit,
};
