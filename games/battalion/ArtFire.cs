// A set-up battery fires on its focus, its planned target, or the best target in range: a shell from each gun arcs onto the target's
// last-known hex (unseen targets take UnseenAccuracy × damage), splash the neighbours, and an unseen battery is heard. A
// battery posted against an enemy point (Plan.Aim) shells that point instead, anywhere in it, at whatever range, once there.
void ArtFire(World w, ref UnitState u)
{
    TypeCfg art = Tc(w, UnitType.Art);
    if (u.Moving || u.Setup < art.SetupTime || u.Cool > 0 || u.Supply < art.AmmoCost) return;
    if (u.P.Kind is "retreat" or "relocate") return;
    ImmutableSortedDictionary<int, Contact>.Builder known = w.F[u.Side].Contacts;
    Contact c = null;
    int aim = u.P.Dest < 0 || Hdist(w.M, u.Tile, u.P.Dest) <= 1 ? u.P.Aim : -1;
    if (aim >= 0 && w.Owner[aim] == u.Side) aim = -1; // taken already
    if (aim >= 0)
    {
        int obj = w.M.ObjAt[aim];
        if (obj >= 0) aim = w.M.Objs[obj].Tiles[(int)(Hash01(u.Id * 1000L + u.Volleys, 3) * w.M.Objs[obj].Tiles.Length)];
    }
    else
    {
    if (u.Focus >= 0 && known.TryGetValue(u.Focus, out Contact fc) && !fc.Heard && fc.Seen && ArtCanHit(w, u.Tile, fc.Tile)) c = fc;
    if (c is null && u.P.Target >= 0 && known.TryGetValue(u.P.Target, out Contact pc) && !pc.Heard) c = pc;
    if (c is null || !ArtCanHit(w, u.Tile, c.Tile))
    {
        int id = PickArtTarget(w, u, known.Values.ToArray());
        c = id >= 0 ? known[id] : null;
    }
    if (c is null) return;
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
    FacW e = w.F[1 - u.Side];
    bool seenByE = e.Contacts.TryGetValue(u.Id, out Contact mine) && mine.Seen;
    w.Fx.Add(new FxRec(w.T, "art", u.Id, c?.Id ?? -1, impact, u.Side, false, unseen, !seenByE)); // shells: they land later (LandImpacts)
    if (!seenByE)
    {
        int side = u.Side;
        int at = u.Tile;
        ImmutableArray<int> hearers = w.U.Where(v => v.Alive && v.Side != side && Hdist(w.M, v.Tile, at) <= art.SoundRange).Select(v => v.Id).Take(4).ToImmutableArray();
        if (hearers.Length > 0 && (mine is null || mine.Heard)) Upsert(w, e, u, false, hearers, SoundSector(w, u.Tile), true, art.SoundError);
    }
}
