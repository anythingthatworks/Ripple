// A set-up battery fires on its focus, its planned target, or the best target in range: shells land on the target's
// last-known hex (unseen targets take UnseenAccuracy × damage), splash the neighbours, and an unseen battery is heard.
void ArtFire(World w, ref UnitState u)
{
    var art = Tc(w, UnitType.Art);
    if (u.Moving || u.Setup < art.SetupTime || u.Cool > 0 || u.Supply < art.AmmoCost) return;
    if (u.P.Kind is "retreat" or "relocate") return;
    var known = w.F[u.Side].Contacts;
    Contact c = null;
    if (u.Focus >= 0 && known.TryGetValue(u.Focus, out var fc) && !fc.Heard && fc.Seen && ArtCanHit(w, u.Tile, fc.Tile)) c = fc;
    if (c is null && u.P.Target >= 0 && known.TryGetValue(u.P.Target, out var pc) && !pc.Heard) c = pc;
    if (c is null || !ArtCanHit(w, u.Tile, c.Tile))
    {
        var id = PickArtTarget(w, u, known.Values.ToArray());
        c = id >= 0 ? known[id] : null;
    }
    if (c is null) return;
    var impact = c.Tile;
    var unseen = !c.Seen;
    AddScar(w, impact, w.C.ScarArt);
    foreach (var n in w.M.Nb[impact]) AddScar(w, n, w.C.ScarArtSplash);
    Degrade(w, impact, w.C.ArtVeg);
    u.Volleys++;
    if (u.Volleys >= w.C.ScootAfter && u.Volleys % w.C.ScootAfter == 0) Trigger(w, ref u, "volleys fired", $"{u.Volleys} volleys from {Tn(w, u.Tile)}");
    u.Cool = art.FireCooldown * (1 + u.Supp);
    u.Supply -= art.AmmoCost;
    u.LastFired = w.T;
    u.Revealed = true;
    w.Fx.Add(new FxRec(w.T, "art", u.Id, c.Id, impact, u.Side));
    var e = w.F[1 - u.Side];
    var seenByE = e.Contacts.TryGetValue(u.Id, out var mine) && mine.Seen;
    for (var j = 0; j < w.U.Length; j++)
    {
        ref var v = ref w.U[j];
        if (!v.Alive || v.Side == u.Side) continue;
        var d = UDistT(w, v, impact);
        if (d > 1) continue;
        if (!seenByE) v.LastUnseenArtT = w.T;
        ApplyHit(w, ref u, ref v, ComputeDamage(w, u, v, false, d >= 0.5f, unseen) * DamageScale(v.Type));
    }
    if (!seenByE)
    {
        var side = u.Side;
        var at = u.Tile;
        var hearers = w.U.Where(v => v.Alive && v.Side != side && Hdist(w.M, v.Tile, at) <= art.SoundRange).Select(v => v.Id).Take(4).ToImmutableArray();
        if (hearers.Length > 0 && (mine is null || mine.Heard)) Upsert(w, e, u, false, hearers, SoundSector(w, u.Tile), true, art.SoundError);
    }
}
