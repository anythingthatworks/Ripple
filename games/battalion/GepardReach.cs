// The hexes a Gepard can drive to from here (steep steps, rivers and lakes stop it) within leash hexes of the great gun.
System.Collections.Generic.HashSet<int> GepardReach(World w, Mission plan, int here, int leash)
{
    System.Collections.Generic.HashSet<int> can = new System.Collections.Generic.HashSet<int> { here };
    System.Collections.Generic.Queue<int> open = new System.Collections.Generic.Queue<int>();
    open.Enqueue(here);
    while (open.Count > 0)
    {
        int t = open.Dequeue();
        foreach (int n in w.M.Nb[t])
            if (!can.Contains(n) && Hdist(w.M, n, plan.Gun) <= leash && MoveCost(w, UnitType.Tank, t, n) < float.PositiveInfinity) { can.Add(n); open.Enqueue(n); }
    }
    return can;
}
