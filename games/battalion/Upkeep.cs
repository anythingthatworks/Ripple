// Cooldowns and suppression wear off, strength recovers, supply is used up and refilled at depots, still infantry digs in
// (leaving trenches), still artillery sets up. A plan held until a time is over then (hold over).
void Upkeep(World w, ref UnitState u, float dt)
{
    Config c = w.C;
    TypeCfg t = Tc(w, u.Type);
    u.Cool = Math.Max(0, u.Cool - dt);
    u.Supp = Math.Max(0, u.Supp - c.SuppDecay * dt);
    if (u.P.Until >= 0 && w.T >= u.P.Until) PlanOver(w, ref u, "hold over", $"held {u.P.Kind} since {u.P.T:0}s");
    RecoverTick(w, ref u, dt);
    if (u.Type == UnitType.Log) { LogiTick(w, ref u, dt); return; }
    if (t.MaxSupply > 0) { float had = u.Supply; u.Supply = Math.Max(0, u.Supply - t.Upkeep * dt); SupplyDropped(w, u, had); }
    if (!u.Moving)
    {
        u.StillT += dt;
        if (u.Type == UnitType.Art) u.Setup += dt;
        if (u.Type == UnitType.Inf)
        {
            if (w.Trench[u.Tile] > 0) u.Entrench = Math.Max(u.Entrench, w.Trench[u.Tile] * c.TrenchHead);
            if (u.StillT > c.DigDelay && u.Supp < c.DigSuppMax && !Wet(w, u.Tile)) u.Entrench = Math.Min(t.MaxEntrench, u.Entrench + t.DigRate * dt);
            byte lv = (byte)(u.Entrench >= 0.95f ? 2 : u.Entrench >= 0.5f ? 1 : 0);
            if (lv > w.Trench[u.Tile]) w.Trench[u.Tile] = lv;
        }
    }
    if (t.MaxSupply > 0 && NearDepot(w, u.Side, u.Tile))
    {
        FacW f = w.F[u.Side];
        float a = Math.Min(Math.Min(t.MaxSupply - u.Supply, c.DepotRate * dt), f.E.Supply);
        if (a > 0) { u.Supply += a; f.E = f.E with { Supply = f.E.Supply - a }; SupplyRose(w, u); }
    }
}
