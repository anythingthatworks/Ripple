// Where a follower squad goes: its place around where its lead squad is going (or standing). With the lead holding still
// and the squad already close, it stays put (-1), dug in where it is.
int FollowDest(World w, UnitState u, UnitState lead)
{
    if (lead.P.Dest < 0 && Hdist(w.M, u.Tile, lead.Tile) <= 4) return -1;
    return SquadHex(w, u.Type, u.Side, u.Slot, lead.P.Dest >= 0 ? lead.P.Dest : lead.Tile);
}
