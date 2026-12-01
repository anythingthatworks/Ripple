// A* over the hex grid: from start to the first hex where goal is true, heading for hT. cost(a, b) is the cost of stepping
// a → b (+∞ = impassable); hMin × distance must never overestimate. Returns the path (start excluded) or null.
int[] AStar(HexMap m, int start, Func<int, bool> goal, int hT, Func<int, int, float> cost, float hMin, int maxExp)
{
    var n = m.N;
    var g = new float[n];
    var closed = new bool[n];
    var seen = new bool[n];
    var came = new int[n];
    var heap = new System.Collections.Generic.PriorityQueue<int, float>();
    g[start] = 0;
    seen[start] = true;
    came[start] = -1;
    heap.Enqueue(start, Hdist(m, start, hT) * hMin);
    var found = -1;
    var exp = 0;
    while (heap.Count > 0)
    {
        var t = heap.Dequeue();
        if (closed[t]) continue;
        closed[t] = true;
        if (goal(t)) { found = t; break; }
        if (++exp > maxExp) break;
        foreach (var nb in m.Nb[t])
        {
            if (closed[nb]) continue;
            var c = cost(t, nb);
            if (!(c < float.PositiveInfinity)) continue;
            var ng = g[t] + c;
            if (!seen[nb] || ng < g[nb])
            {
                seen[nb] = true;
                g[nb] = ng;
                came[nb] = t;
                heap.Enqueue(nb, ng + Hdist(m, nb, hT) * hMin);
            }
        }
    }
    if (found < 0) return null;
    var path = ImmutableArray.CreateBuilder<int>();
    for (var t = found; t != start; t = came[t]) path.Add(t);
    path.Reverse();
    return path.ToArray();
}
