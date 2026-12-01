// The route for a unit (testbed pathFor): trucks on safe routes never enter danger from safety, units retreating avoid
// threat, artillery avoids areas it abandoned. stopAdj: any free hex next to the destination will do. Null if none.
int[] PathFor(World w, UnitState u, int dest, bool stopAdj, bool safeOpt, int start)
{
    var c = w.C;
    var sp = Tc(w, u.Type).Speed;
    var safe = u.Type == UnitType.Log || safeOpt;
    var avoidOcc = u.BlockedT > 0;
    var dz = u.P.Safe;
    var art = Tc(w, UnitType.Art);
    float Cost(int a, int b)
    {
        var cost = MoveCost(w, u.Type, a, b);
        if (float.IsPositiveInfinity(cost)) return cost;
        if (u.Type == UnitType.Log && safe && b != dest && UnsafeFor(w, u.Side, b))
        {
            if (!UnsafeFor(w, u.Side, a)) return float.PositiveInfinity;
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
    return AStar(w.M, start, goal, dest, Cost, c.RoadMult * c.CostFlat / sp, 30000);
}
