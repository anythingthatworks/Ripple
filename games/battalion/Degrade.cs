// Fire wears forests and cities down; a forest at 0 is shattered: no sight block, no cover.
void Degrade(World w, int t, float v)
{
    if (t < 0 || !(w.Forest[t] || w.M.Feat[t] == Feature.City)) return;
    w.VegHP[t] = Math.Max(0, w.VegHP[t] - v);
    if (w.Forest[t] && w.VegHP[t] <= 0)
    {
        w.Forest[t] = false;
        w.Shattered[t] = true;
        LogEvent(w, $"Forest at {Tn(w, t)} shattered by fire");
    }
}
