// A Gepard's beat (which: 0 the left flank as the defenders see the players coming, 1 the right, 2 the middle): four waypoints on an arc in front of the great
// gun, 700 m out on the flanks and 450 m in the middle, on ground tracks can cross, high if they can be (its radar sees further).
int[] GepardRoute(World w, Mission plan, int which)
{
    if (plan.Gun < 0) return [];
    HexMap m = w.M;
    Vector2 at = HexCenter(m, w.C.HexMeters, plan.Gun);
    float far = which == 2 ? 450 : 700, middle = which == 0 ? -0.95f : which == 1 ? 0.95f : 0;
    System.Collections.Generic.List<int> route = new System.Collections.Generic.List<int>();
    for (int k = 0; k < 4; k++)
    {
        float a = plan.Toward + middle + (k - 1.5f) * 0.3f;
        int near = HexAt(m, w.C.HexMeters, at.X + MathF.Sin(a) * far, at.Y - MathF.Cos(a) * far);
        if (near < 0) continue;
        int[] open = InRadius(m, near, 3).Where(t => Passable(w, UnitType.Tank, t) && !m.Forest[t] && m.Feat[t] == Feature.None && !plan.Posts.Contains(t) && !route.Contains(t)).ToArray();
        if (open.Length > 0) route.Add(open.MaxBy(t => m.Elev[t] - Hdist(m, t, near) * 0.5f));
    }
    return [.. route];
}
