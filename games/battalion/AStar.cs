// A* over the hex grid: from start to the first hex where goal is true, heading for hT. cost(a, b) is the cost of stepping
// a → b (+∞ = impassable); hMin × distance must never overestimate. Returns the path (start excluded) or null.
int[] AStar(HexMap m, int start, Func<int, bool> goal, int hT, Func<int, int, float> cost, float hMin, int maxExp)
{
    int n = m.N;
    float[] g = new float[n];
    bool[] closed = new bool[n];
    bool[] seen = new bool[n];
    int[] came = new int[n];
    System.Collections.Generic.PriorityQueue<int, float> heap = new System.Collections.Generic.PriorityQueue<int, float>();
    g[start] = 0;
    seen[start] = true;
    came[start] = -1;
    heap.Enqueue(start, Hdist(m, start, hT) * hMin);
    int found = -1;
    int exp = 0;
    while (heap.Count > 0)
    {
        int t = heap.Dequeue();
        if (closed[t]) continue;
        closed[t] = true;
        if (goal(t)) { found = t; break; }
        if (++exp > maxExp) break;
        foreach (int nb in m.Nb[t])
        {
            if (closed[nb]) continue;
            float c = cost(t, nb);
            if (!(c < float.PositiveInfinity)) continue;
            float ng = g[t] + c;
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
    ImmutableArray<int>.Builder path = ImmutableArray.CreateBuilder<int>();
    for (int t = found; t != start; t = came[t]) path.Add(t);
    path.Reverse();
    return path.ToArray();
}
