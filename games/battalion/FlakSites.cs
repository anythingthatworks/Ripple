// Where Red's flak guns stand: six hexes in front of the great gun (three about 650 m out, two at 350 m, one at 150 m), each the highest open one near its
// place, off the roads and away from the defenders' posts.
ImmutableArray<int> FlakSites(HexMap m, float hm, Mission plan)
{
    if (plan.Gun < 0) return ImmutableArray<int>.Empty;
    Vector2 at = HexCenter(m, hm, plan.Gun);
    ImmutableArray<int>.Builder sites = ImmutableArray.CreateBuilder<int>();
    foreach ((float far, float bearing) in new[] { (650f, -0.9f), (650f, 0f), (650f, 0.9f), (350f, -0.6f), (350f, 0.6f), (150f, 0f) })
    {
        float a = plan.Toward + bearing;
        Vector2 p = at + new Vector2(MathF.Sin(a), -MathF.Cos(a)) * far;
        int near = HexAt(m, hm, p.X, p.Y);
        if (near < 0) continue;
        int[] open = InRadius(m, near, 3).Where(t => !m.River[t] && !m.Lake[t] && !m.Forest[t] && !m.Road[t] && m.Feat[t] == Feature.None
            && Hdist(m, t, plan.Gun) > 1 && !plan.Posts.Contains(t) && !sites.Contains(t)).ToArray();
        if (open.Length > 0) sites.Add(open.MaxBy(t => m.Elev[t] - Hdist(m, t, near) * 0.5f));
    }
    return sites.ToImmutable();
}
