// Cost of stepping a → b for a unit type (testbed moveCost): steep steps and rivers (for vehicles) are impassable.
float MoveCost(World w, UnitType type, int a, int b)
{
    Config c = w.C;
    bool veh = !IsFoot(type);
    if (a != b && !StepOK(w, a, b)) return float.PositiveInfinity;
    if (Wet(w, b) && veh) return float.PositiveInfinity;
    if (w.M.Lake[b] && !w.M.Bridge[b]) return float.PositiveInfinity;
    float cost = Wet(w, b) ? c.CostRiverFoot : c.CostFlat;
    if (w.Forest[b]) cost *= veh ? c.CostForestVeh : c.CostForestFoot;
    int up = w.M.Elev[b] - w.M.Elev[a];
    if (up > 0) cost += up * c.CostPerUphill;
    if (veh && ScarStage(w, b) >= 2) cost *= c.CraterVehCost;
    if (w.M.Feat[b] == Feature.City) cost *= c.CostCity;
    if (RoadE(w.M, a, b)) cost *= Tc(w, type).Road;
    else if (type == UnitType.Log) cost *= c.LogOffroadMult;
    return cost;
}
