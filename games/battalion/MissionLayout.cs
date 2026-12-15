// Lays the mission out on a map: the great gun on the highest open hex near the middle of the top fifth, and in front of it, toward the players' staging area
// (StartTile), three lines of defenders: a few outposts 1 km out, a trench line at 600 m and another at 300 m, spread over the half circle that faces the staging
// area, and two squads at the gun itself.
Mission MissionLayout(HexMap m, float hm)
{
    if (m.N == 0) return new Mission(-1, 0, ImmutableArray<int>.Empty, ImmutableArray<int>.Empty);
    bool Open(int t) => !m.River[t] && !m.Lake[t] && !m.Forest[t] && m.Feat[t] == Feature.None;
    int aim = (int)(m.H * 0.2f) * m.W + m.W / 2;
    int gun = InRadius(m, aim, 7).Where(Open).DefaultIfEmpty(aim).MaxBy(t => m.Elev[t] * 3 - Hdist(m, t, aim) * 0.4f + (Open(t) ? 0 : -100));
    Vector2 at = HexCenter(m, hm, gun), home = HexCenter(m, hm, StartTile(m));
    float toward = MathF.Atan2(home.X - at.X, at.Y - home.Y);
    ImmutableArray<int>.Builder posts = ImmutableArray.CreateBuilder<int>();
    ImmutableArray<int>.Builder line = ImmutableArray.CreateBuilder<int>();
    foreach ((int r, int count, int l) in new[] { (20, 3, 0), (12, 7, 1), (6, 6, 2), (1, 2, 3) })
    {
        // the ring's dry hexes on the side facing the players, by bearing
        (int T, float A)[] ring = InRadius(m, gun, r).Where(t => Hdist(m, t, gun) == r && !m.River[t] && !m.Lake[t])
            .Select(t => { Vector2 p = HexCenter(m, hm, t); return (t, WrapPi(MathF.Atan2(p.X - at.X, at.Y - p.Y) - toward)); })
            .Where(x => MathF.Abs(x.Item2) <= (r == 1 ? MathF.PI : 1.35f)).OrderBy(x => x.Item2).ToArray();
        for (int k = 0; k < count && ring.Length > 0; k++)
        {
            int t = ring[(int)((k + 0.5f) / count * ring.Length)].T;
            if (posts.Contains(t)) continue;
            posts.Add(t);
            line.Add(l);
        }
    }
    return new Mission(gun, toward, posts.ToImmutable(), line.ToImmutable());
}
