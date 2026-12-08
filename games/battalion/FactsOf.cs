Facts FactsOf(World w, UnitState u, Ctx k)
{
    Config c = w.C;
    float fr = 0, en = 0, unseen = 0;
    foreach (UnitState v in w.U)
        if (v.Side == u.Side && v.Type != UnitType.Log && v.Alive && Hdist(w.M, v.Tile, u.Tile) <= c.OddsRadius) fr += Pow(w, v.Type) * v.Strength / 100;
    foreach (Contact e in k.CombatKnown)
    {
        if (Ago(w, e.T) > c.Contact) continue;
        if (CanThreat(w, e, u.Tile) || Hdist(w.M, e.Tile, u.Tile) <= c.OddsRadius) en += Pow(w, e.Type) * e.Strength / 100;
    }
    foreach (HitRec h in u.Hits)
    {
        if (Ago(w, h.T) > c.Contact) continue;
        if (!k.CombatKnown.Any(e => e.Id == h.By && Ago(w, e.T) <= c.Contact)) unseen += h.Dmg / 100;
    }
    en += unseen * c.UnseenFire;
    float odds = en > 0 ? fr / en : float.PositiveInfinity;
    return new Facts(odds, fr, en, unseen * c.UnseenFire, NeedsRecover(w, u), NeedsSupply(w, u), Ago(w, u.LastContactT) < c.Contact,
        u.Type == UnitType.Inf && u.Entrench >= 0.5f);
}
