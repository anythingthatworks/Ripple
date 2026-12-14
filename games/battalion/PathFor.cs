// The route for a unit (testbed pathFor): trucks go out of their way to stay out of danger, units retreating and
// assaulters on the march avoid threat, squads marching to their post keep off enemy territory, artillery avoids areas it abandoned. stopAdj: any free hex next to the destination will do. Null if none.
int[] PathFor(World w, UnitState u, int dest, bool stopAdj, bool safeOpt, int start)
{
    Config c = w.C;
    float sp = Tc(w, u.Type).Speed;
    bool safe = u.Type == UnitType.Log || safeOpt;
    bool avoidOcc = u.BlockedT > 0;
    bool dz = u.P.Safe;
    TypeCfg art = Tc(w, UnitType.Art);
    float Cost(int a, int b)
    {
        float cost = MoveCost(w, u.Type, a, b);
        if (float.IsPositiveInfinity(cost)) return cost;
        if (u.Type == UnitType.Log && b != dest && UnsafeFor(w, u.Side, b)) cost += c.LogEscapePenalty;
        if (u.P.Node == "post" && u.Type != UnitType.Log && !u.Assaulter && b != dest && w.Territory[b] == 1 - u.Side)
        {
            if (w.Territory[a] != 1 - u.Side) return float.PositiveInfinity;
            cost += c.LogEscapePenalty;
        }
        if (avoidOcc && b == u.BlockTile && StepBlocked(w, u, b)) return float.PositiveInfinity;
        if (u.Type == UnitType.Art && AbandonedNear(w, u, b) && !AbandonedNear(w, u, a)) cost += art.AbandonPathCost;
        if (dz) cost += w.F[u.Side].Th[b] * c.ThRetreatCost;
        return cost / sp;
    }
    Func<int, bool> goal = stopAdj
        ? t => Hdist(w.M, t, dest) <= 1 && (u.Type == UnitType.Log || t == u.Tile || ParkedFriend(w, u, t) == 0) && !StepBlocked(w, u, t) && !(Wet(w, t) && !Wet(w, dest))
        : t => t == dest;
    return AStar(w.M, start, goal, dest, Cost, Tc(w, u.Type).Road * c.CostFlat / sp, 30000);
}
