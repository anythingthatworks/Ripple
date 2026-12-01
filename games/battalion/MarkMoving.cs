// Moving ends digging in, artillery setup and the volleys fired from a hex.
void MarkMoving(World w, ref UnitState u)
{
    u.DryFail = false;
    if (u.Type == UnitType.Art) { u.Volleys = 0; u.Setup = 0; }
    u.P = u.P with { Moved = true };
    u.Moving = true;
    u.LastMoveT = w.T;
    u.Entrench = 0;
    u.StillT = 0;
    u.HoldAdj = false;
}
