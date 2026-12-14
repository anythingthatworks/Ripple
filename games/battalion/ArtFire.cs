// A set-up battery fires a mission (TypeCfg.Burst shells from each gun) on its focus, its planned target, or the best target in range: the shells arc onto the target's
// last-known hex, and an unseen battery is heard. Then it waits (FireCooldown) before the next. It never fires close to its own side (DangerClose). A
// battery posted against an enemy point (Plan.Aim) shells that point instead, anywhere in it, at whatever range, once there.
void ArtFire(World w, ref UnitState u)
{
    TypeCfg art = Tc(w, UnitType.Art);
    if (u.Moving || u.Setup < art.SetupTime || u.Cool > 0 || u.Supply < art.AmmoCost) return;
    if (u.P.Kind is "retreat" or "relocate") return;
    int side = u.Side, at = u.Tile;
    Contact c = null;
    int aim = u.P.Dest < 0 || Hdist(w.M, u.Tile, u.P.Dest) <= 1 ? u.P.Aim : -1;
    if (aim >= 0 && w.Owner[aim] == side) aim = -1; // taken already
    if (aim >= 0)
    {
        int obj = w.M.ObjAt[aim];
        if (obj >= 0) aim = w.M.Objs[obj].Tiles[(int)(Hash01(u.Id * 1000L + (long)w.T, 3) * 0.999f * w.M.Objs[obj].Tiles.Length)];
        if (DangerClose(w, side, aim)) aim = -1;
    }
    if (aim < 0)
    {
        Contact[] known = w.F[side].Contacts.Values.Where(k => !DangerClose(w, side, k.Tile)).ToArray();
        int focus = u.Focus, planned = u.P.Target;
        c = known.FirstOrDefault(k => (k.Id == focus && k.Seen || k.Id == planned) && !k.Heard && ArtCanHit(w, at, k.Tile));
        if (c is null)
        {
            int id = PickArtTarget(w, u, known);
            c = known.FirstOrDefault(k => k.Id == id);
        }
        if (c is null) { u.Cool = w.C.Pace; return; }
    }
    int impact = aim >= 0 ? aim : c.Tile;
    bool unseen = c is null || !c.Seen;
    u.Volleys++;
    u.Cool = art.FireCooldown * (1 + u.Supp);
    u.Supply -= art.AmmoCost;
    AmmoUsed(w, ref u);
    u.LastFired = w.T;
    u.Revealed = true;
    u.AimTile = impact;
    FacW e = w.F[1 - side];
    bool seenByE = e.Contacts.TryGetValue(u.Id, out Contact mine) && mine.Seen;
    w.Fx.Add(new FxRec(w.T, "art", u.Id, c?.Id ?? -1, impact, side, true, unseen, !seenByE)); // shells: they land later (LandImpacts)
    if (!seenByE)
    {
        ImmutableArray<int> hearers = w.U.Where(v => v.Alive && v.Side != side && Hdist(w.M, v.Tile, at) <= art.SoundRange).Select(v => v.Id).Take(4).ToImmutableArray();
        if (hearers.Length > 0 && (mine is null || mine.Heard)) Upsert(w, e, u, false, hearers, SoundSector(w, u.Tile), true, art.SoundError);
    }
}
