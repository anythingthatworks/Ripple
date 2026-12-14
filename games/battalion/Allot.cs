// Who takes which station: the closest man and station first, then the closest of those left, so nobody crosses the squad. Men at their places (by body id); returns body id to station.
System.Collections.Generic.Dictionary<int, int> Allot(System.Collections.Generic.List<(int Body, Vector2 P)> men, System.Collections.Generic.List<Vector2> stations)
{
    System.Collections.Generic.Dictionary<int, int> got = new System.Collections.Generic.Dictionary<int, int>();
    System.Collections.Generic.HashSet<int> taken = new System.Collections.Generic.HashSet<int>();
    foreach ((int b, int s, float _) in men.SelectMany(x => stations.Select((q, i) => (x.Body, Station: i, D: Vector2.DistanceSquared(x.P, q)))).OrderBy(x => x.D).ThenBy(x => x.Body).ThenBy(x => x.Station))
    {
        if (got.ContainsKey(b) || taken.Contains(s)) continue;
        got[b] = s;
        taken.Add(s);
    }
    foreach ((int b, Vector2 _) in men) got.TryAdd(b, b % Math.Max(1, stations.Count)); // more men than stations: two share
    return got;
}
