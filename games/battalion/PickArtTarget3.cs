// v3 artillery targeting by expected damage: cover, likely entrenchment (infantry still for 20 s), splash on neighbours,
// ×1.5 on a pinned or assaulted target.
int PickArtTarget3(World w, UnitState u, Ctx k)
{
    TypeCfg art = Tc(w, UnitType.Art);
    ImmutableHashSet<int> ast = AssaultTargets(w, u.Side);
    int best = -1; float bs = -1f;
    foreach (Contact c in k.Known)
    {
        if (c.Heard || c.Type == UnitType.Log || !ArtCanHit(w, u.Tile, c.Tile)) continue;
        TypeCfg tt = Tc(w, c.Type);
        float b = tt.Hard ? art.HardAttack : art.SoftAttack;
        float dug = c.Type == UnitType.Inf && Ago(w, c.MovedT) > 20 ? 0.8f * w.C.EntrenchVsArtMult : 0;
        float ed = b / (1 + Math.Max(-0.5f, CoverOf(w, c.Tile, true)) + dug) * (c.Seen ? 1 : art.UnseenAccuracy);
        foreach (Contact o in k.Known)
            if (o.Id != c.Id && o.Type != UnitType.Log && Hdist(w.M, o.Tile, c.Tile) == 1) ed += b * art.Splash / (1 + Math.Max(-0.5f, CoverOf(w, o.Tile, true)));
        if (PinnedBy(w, u.Side, c.Id) || ast.Contains(c.Id)) ed *= 1.5f;
        if (ed > bs) { bs = ed; best = c.Id; }
    }
    return best;
}
