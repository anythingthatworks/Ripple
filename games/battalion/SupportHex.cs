// The best hex for squad u to fight from around its standing lead squad, and what is good about it: one it can hit a known
// enemy from (or the point its battalion is posted against), in cover (forest, buildings, a trench), high, near the lead and
// near where it is. With no enemy known and no point to fire on (a garrison), each squad guards its own side of the place (GuardScore). A squad only leaves where it is for something clearly better, the more so when dug in there.
(int Hex, string Why) SupportHex(World w, UnitState u, UnitState lead)
{
    HexMap m = w.M;
    int side = u.Side;
    UnitType type = u.Type;
    int r = type == UnitType.Tank ? w.C.SupportTank : w.C.SupportInf;
    Contact[] foes = w.F[side].Contacts.Values.Where(c => !c.Heard && c.Type != UnitType.Log && Hdist(m, c.Tile, lead.Tile) <= 28)
        .OrderBy(c => Hdist(m, c.Tile, lead.Tile)).ThenBy(c => c.Id).Take(6).ToArray();
    bool guard = foes.Length == 0 && u.P.Aim < 0 && type == UnitType.Inf;
    float threat = guard ? ThreatDir(m, w.C.HexMeters, w.Territory, side, HexCenter(m, w.C.HexMeters, lead.Tile)) : 0;
    if (guard) r = 5;
    ImmutableHashSet<int> taken = w.U.Where(v => v.Alive && v.Id != u.Id && v.Type != UnitType.Log).SelectMany(v => new[] { v.Tile, v.P.Dest }).ToImmutableHashSet();
    (float Score, string Why) Rate(int h)
    {
        int hits = 0, exposed = 0;
        foreach (Contact c in foes)
        {
            int d = Hdist(m, h, c.Tile);
            if (d > 20 || !SeeLine(w, h, c.Tile)) continue;
            if (d <= RangeOf(w, type, h, c.Tile)) hits++;
            if (c.Type != UnitType.Art && d <= RangeOf(w, c.Type, c.Tile, h)) exposed++;
        }
        bool aim = hits == 0 && u.P.Aim >= 0 && Hdist(m, h, u.P.Aim) <= RangeOf(w, type, h, u.P.Aim) && SeeLine(w, h, u.P.Aim);
        float cover = Math.Max(0, CoverOf(w, h, false)) + (type == UnitType.Inf ? w.Trench[h] * 0.25f : 0);
        float score = (hits > 0 ? 4 + Math.Min(2, hits - 1) * 0.75f : aim ? 2 : 0) + cover * (type == UnitType.Inf ? 4 : 2) - Math.Max(0, exposed - 1) * 0.6f / (1 + cover)
            + Math.Clamp(m.Elev[h] - m.Elev[lead.Tile], -2, 2) * 0.6f - (guard ? 0 : Hdist(m, h, lead.Tile) * 0.5f) - Hdist(m, h, u.Tile) * (guard ? 0.1f : 0.3f);
        if (guard) score += 2 * GuardScore(w, lead.Tile, threat, u.Slot, h);
        string why = (hits > 0 ? "firing on the enemy" : aim ? "facing the target" : guard ? "guarding its side" : "in reserve") + (w.Forest[h] ? " from the trees" : m.Feat[h] == Feature.City ? " from the buildings" : cover > 0.2f ? " from cover" : "");
        return (score, why);
    }
    int best = -1;
    (float Score, string Why) top = (float.MinValue, "");
    foreach (int h in InRadius(m, lead.Tile, r))
    {
        if (h == lead.Tile || (h != u.Tile && taken.Contains(h)) || !SquadOk(w, type, side, h) || Wet(w, h)) continue;
        if (!u.Assaulter && w.Territory[h] == 1 - side && h != u.Tile) continue;
        (float Score, string Why) now = Rate(h);
        if (h == u.Tile) now.Score += 1.2f + 1.5f * u.Entrench;
        if (now.Score > top.Score) { top = now; best = h; }
    }
    return best >= 0 ? (best, top.Why) : (u.Tile, "holding");
}
