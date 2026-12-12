// A side's opening, on the first tick: an infantry battalion dug in at each town, factory and oil field it holds and at each
// of its supply points (entry roads).
void Deploy(World w, StrategyMap s, int f)
{
    int count = 0;
    foreach (StratNode p in s.Nodes)
    {
        if (p.Owner != f || p.Kind is not ("town" or "factory" or "oil" or "supply")) continue;
        if (AddBattalion(w, s, UnitType.Inf, f, p.Tile, p, p.Tile, $"holding the {(p.Kind == "supply" ? "supply point" : p.Kind)}", -1)) count++;
    }
    LogEvent(w, $"{SideName(f)} opens with {count} infantry battalions");
}
