// A unit destroyed (by a unit, or by nothing): battle damage and a wreck, its killer's side forgets it, losses and kills
// counted. A player or the players' vehicle is only downed, and comes back after a while. In the mission a player is first
// downed: he bleeds out after BleedSeconds unless a medic gets him up, and fights on lying down; hit again, he is dead.
void Kill(World w, ref UnitState u, int byId)
{
    if (!u.Alive) return;
    if (u.Type == UnitType.Player && w.C.Mission && u.BleedUntil < 0)
    {
        u.BleedUntil = w.T + w.C.BleedSeconds;
        u.Strength = w.C.DownedHp;
        UnitState downer = HasUnit(w, byId) ? w.U[w.Ix[byId]] : default;
        LogEvent(w, $"{SideName(u.Side)} {UnitName(u)} down{(downer.Id > 0 ? $" by {SideName(downer.Side)} {UnitName(downer)}" : "")}"); // the killfeed reads it
        return;
    }
    u.BleedUntil = -1;
    AddScar(w, u.Tile, w.C.ScarDeath);
    w.Wreck[u.Tile] = (byte)Math.Min(9, w.Wreck[u.Tile] + 1);
    for (int i = 0; i < w.U.Length; i++) if (w.U[i].Focus == u.Id) w.U[i].Focus = -1;
    UnitState by = HasUnit(w, byId) ? w.U[w.Ix[byId]] : default;
    if (byId > 0 && by.Id > 0)
    {
        FacW kf = w.F[by.Side];
        if (kf.Contacts.TryGetValue(u.Id, out Contact c) && (c.Seen || by.Type != UnitType.Art)) kf.Contacts.Remove(u.Id);
    }
    u.Alive = false;
    u.Strength = Math.Min(u.Strength, 0);
    if (u.Truck > 0 && HasUnit(w, u.Truck)) Trigger(w, ref Un(w, u.Truck), "squad lost", $"#{u.Id} destroyed"); // its truck goes home
    if (w.Occ[u.Tile] == u.Id) w.Occ[u.Tile] = 0;
    if (IsPlayerT(u.Type)) u.DownUntil = w.T + (u.Type == UnitType.Player ? w.C.RespawnSeconds : 30) / 1;
    if (u.Type != UnitType.Log)
    {
        w.F[u.Side].S = w.F[u.Side].S with { Losses = w.F[u.Side].S.Losses + 1 };
        if (by.Id > 0) w.F[by.Side].S = w.F[by.Side].S with { Kills = w.F[by.Side].S.Kills + 1 };
    }
    LogEvent(w, $"{SideName(u.Side)} {UnitName(u)} destroyed{(by.Id > 0 ? $" by {SideName(by.Side)} {UnitName(by)}" : "")}");
}
