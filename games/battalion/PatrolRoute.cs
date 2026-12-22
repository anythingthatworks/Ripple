// A patrol's beat (which: 0 the left flank as the defenders see the players coming, 1 the right): five waypoints on an arc about 750 m out from the great gun,
// between its outposts and its outer trench line, each moved to the best cover within 2 hexes of it (a wood or a building: a patrol stops where it can hide, and
// near a friendly post, if one is close).
int[] PatrolRoute(HexMap m, float hm, Mission plan, int which)
{
    if (plan.Gun < 0) return [];
    Vector2 at = HexCenter(m, hm, plan.Gun);
    (int T, float A)[] ring = InRadius(m, plan.Gun, 15).Where(t => Hdist(m, t, plan.Gun) == 15 && !m.River[t] && !m.Lake[t])
        .Select(t => { Vector2 p = HexCenter(m, hm, t); return (t, WrapPi(MathF.Atan2(p.X - at.X, at.Y - p.Y) - plan.Toward)); })
        .Where(x => which == 0 ? x.Item2 < -0.15f && x.Item2 > -1.6f : x.Item2 > 0.15f && x.Item2 < 1.6f).OrderBy(x => x.Item2).ToArray();
    if (ring.Length == 0) return [];
    float Cover(int t) => (m.Forest[t] ? 3 : 0) + (m.Feat[t] != Feature.None ? 4 : 0) + (plan.Posts.Any(p => Hdist(m, p, t) <= 2) ? 2 : 0) - Hdist(m, t, plan.Gun) % 15 * 0.1f;
    int[] route = new int[5];
    for (int k = 0; k < 5; k++)
    {
        int near = ring[(int)((k + 0.5f) / 5 * ring.Length)].T;
        route[k] = InRadius(m, near, 2).Where(t => !m.River[t] && !m.Lake[t]).DefaultIfEmpty(near).MaxBy(t => Cover(t) - Hdist(m, t, near) * 0.3f);
    }
    return route;
}
